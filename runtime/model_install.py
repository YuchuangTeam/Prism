"""Source order for model files, scoped to Control's packaged installer process."""
import errno
import importlib.util
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from urllib.parse import urlsplit

HF = "https://huggingface.co"
MIRROR = "https://hf-mirror.com"
MS = "https://www.modelscope.cn"


def sources(url, mirrors):
    """Preserve HF revisions and subfolders. Control already tries listed MS hosts first."""
    if not url.startswith(HF + "/"):
        return [url]
    parsed = urlsplit(url)
    parts = parsed.path.lstrip("/").split("/", 4)
    if parsed.query or parsed.fragment or len(parts) != 5 or parts[2] != "resolve" or not all(parts):
        return [url]
    owner, repo, _, _, name = parts
    # Qwen4 and NemoChonk have their own outer retry loops and pass those URLs as mirrors.
    tried = any(urlsplit(m).hostname in ("www.modelscope.cn", "modelscope.cn", "www.modelscope.ai", "modelscope.ai")
                for m in mirrors)
    first = [] if tried else [f"{MS}/models/{owner}/{repo}/resolve/master/{name}"]
    return first + [MIRROR + parsed.path, url]


def use_sources(setup):
    transfer = setup.download
    run = setup.run
    # Handle single-file ModelScope routing here too, so the HF mirror and final
    # fallback cannot be remapped back to a ModelScope host that already failed.
    setup.ms_file = lambda url: None

    def download(url, dst, what=None, mirrors=(), expect=None, **options):
        urls = sources(url, mirrors)
        if len(urls) == 1:
            return transfer(url, dst, what, mirrors=mirrors, expect=expect, **options)
        pin = setup.file_pin(url) or expect
        # Only share partial downloads between new hosts when the bytes are pinned.
        if pin and all(pin):
            mirrors = tuple(dict.fromkeys((*mirrors, *urls)))
        for i, address in enumerate(urls):
            more = i + 1 < len(urls)
            try:
                with setup.next_source_follows(more):
                    return transfer(address, dst, what, mirrors=mirrors, expect=pin, **options)
            except (SystemExit, OSError) as error:
                if not more or isinstance(error, SystemExit) and error.code != 1:
                    raise
                if isinstance(error, OSError) and error.errno in (errno.EACCES, errno.ENOSPC, errno.EROFS):
                    raise  # local write/space error
                setup.warn(f"{dst.name}: {urlsplit(address).hostname} unavailable, trying {urlsplit(urls[i+1]).hostname}")

    def run_tool(cmd, *args, **options):
        # The optional Qwen draft layer has its own downloader and pinned tensor hashes.
        if (len(cmd) <= 2 or str(cmd[1]) != str(setup.ROOT / "tools" / "mtp_fetch.py")
                or cmd[2] != "fetch" or options.get("check") is not False):
            return run(cmd, *args, **options)
        for source, endpoint in (("modelscope", HF), ("huggingface", MIRROR), ("huggingface", HF)):
            env = dict(options["env"], STRATA_SOURCE=source, HF_ENDPOINT=endpoint)
            if endpoint == MIRROR:
                env.pop("HF_TOKEN", None)
                env.pop("HUGGING_FACE_HUB_TOKEN", None)
            result = run(cmd, *args, **{**options, "env": env})
            if result.returncode not in (1, 3, 4, 6):  # success, offline or cancellation
                break
        return result

    setup.download = download
    setup.run = run_tool


class InstallerProcesses:
    """Keep Control's own job tracking, cancellation and acquisition checks.

    Its MCP server starts a detached --install-job, which in turn starts setup.py.
    Pass the adapter along only on those two launches, never to a generic child.
    """
    def __init__(self, control):
        self.control = control

    def __getattr__(self, name):
        return getattr(subprocess, name)

    def Popen(self, cmd, *args, **kwargs):
        if isinstance(cmd, list) and len(cmd) > 2:
            path = Path(cmd[1])
            if (path == self.control / "tools" / "strata_mcp.py" and cmd[2] == "--install-job"
                    or path == self.control / "setup.py"):
                cmd = [cmd[0], str(Path(__file__).resolve()), *cmd[1:]]
        return subprocess.Popen(cmd, *args, **kwargs)


def fetch_draft(setup, model, label):
    """Only fetch Control's own companion beside this installed model."""
    from model_defaults import SIDECARS, sidecar_ready
    from strata_control import state_epoch

    if not re.fullmatch(r"[a-zA-Z0-9_.-]+", model):
        raise ValueError("Invalid installation ID")
    recipe = Path(os.environ["STRATA_INSTALL_DIR"]) / f"strata-{model}.json"
    cfg = json.loads(recipe.read_text(encoding="utf-8-sig"))
    kind = {"muse-glimmer": "glimmer", "nemochonk": "nemochonk", "deepseek41": "dsv41"}.get(cfg.get("arch"))
    if not kind or cfg.get("custom") or cfg.get("own_gguf_dir") or not state_epoch.untouched(cfg):
        raise ValueError("Not a managed installation")
    expected, attr, key = SIDECARS[kind]
    family = getattr(setup, kind + "_family")
    name = getattr(family, attr)
    args = cfg["args"]
    path = Path(args[args.index("--model") + 1])
    if expected != label or not path.is_absolute() or not path.is_file() or Path(name).name != name:
        raise ValueError("Model or drafter changed")
    if sidecar_ready(family, cfg, name, key):
        return
    dst = path.with_name(name)
    if cfg.get(key) and Path(cfg[key]) != dst or dst.is_symlink():
        raise ValueError("Nonstandard drafter location")
    fetch = getattr(setup, kind + "_fetch")
    fetch(None, name, path.parent, False)
    if not sidecar_ready(family, cfg, name, key):
        raise ValueError("Incomplete drafter")


def main():
    sys.argv.pop(0)
    script = Path(sys.argv[0]).resolve()
    root = Path(os.environ["STRATA_CONTROL_DIR"]).resolve()
    if os.environ.get("STRATA_CONTROL_INSTALL") != "1" or script not in (root / "tools" / "strata_mcp.py", root / "setup.py"):
        raise RuntimeError("Expected a packaged Control installer")
    # Keep the authenticated HF endpoint on the original host. Mirror requests
    # are anonymous, including when the user has HF_TOKEN in the environment.
    os.environ.update(STRATA_SOURCE="modelscope", HF_ENDPOINT=HF, MODELSCOPE_ENDPOINT=MS)
    sys.path[:0] = [str(root), str(root / "tools")]
    spec = importlib.util.spec_from_file_location(script.stem, script)
    module = importlib.util.module_from_spec(spec)
    sys.modules[script.stem] = module
    spec.loader.exec_module(module)
    sys.path.append(str(Path(__file__).resolve().parent))
    if script.name == "strata_mcp.py":
        if "--install-job" not in sys.argv:
            from model_defaults import extend_catalog
            extend_catalog(module.Strata)
        module.subprocess = InstallerProcesses(root)
        return module.main()
    use_sources(module)
    if sys.argv[1:2] == ["--prism-draft"]:
        from strata_control.parentwatch import exit_with_parent
        exit_with_parent()
        module.jsonl_start()
        fetch_draft(module, *sys.argv[2:])
        module.event("done", exit_code=0)
        return 0
    module.say("  Prism: ModelScope -> hf-mirror.com -> huggingface.co")
    code = module.main() or 0
    module.event("done", exit_code=code, run_config=str(module._RUN_CONFIGS[-1]) if module._RUN_CONFIGS else None)
    return code


if __name__ == "__main__":
    sys.exit(main())
