"""Offline integration tests with the staged Control installer. Run with python -B tests/downloads.py."""
from contextlib import redirect_stdout
import hashlib
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from urllib.error import HTTPError
from types import SimpleNamespace
from unittest.mock import patch

app = Path(__file__).resolve().parents[1]
control = app / "stage/runtime/control"
sys.path[:0] = [str(app / "runtime"), str(control), str(control / "tools")]
os.environ.update(STRATA_SOURCE="modelscope", HF_ENDPOINT="https://huggingface.co",
                  MODELSCOPE_ENDPOINT="https://www.modelscope.cn", HF_TOKEN="example-only")
import model_install as policy
import setup
from strata_control import transfer

url = policy.HF + "/example/model/resolve/" + "a" * 40 + "/nested/model.gguf"
ms = policy.MS + "/models/example/model/resolve/master/nested/model.gguf"
mirror = url.replace(policy.HF, policy.MIRROR)
data = b"a tiny model"
pin = len(data), hashlib.sha256(data).hexdigest()
policy.use_sources(setup)


class Downloads(unittest.TestCase):
    def test_glimmer_fetches_only_one_pinned_draft_and_reuses_it(self):
        family = setup.glimmer_family
        name = family.DFLASH_FILE
        with tempfile.TemporaryDirectory() as root, patch.dict(os.environ, STRATA_INSTALL_DIR=root), redirect_stdout(io.StringIO()):
            folder = Path(root) / "models with spaces"
            folder.mkdir()
            model = folder / "model.gguf"
            model.write_bytes(b"unchanged")
            args = ["--model", str(model)]
            cfg = dict(arch="muse-glimmer", args=args, args_written=args, drafting="off")
            recipe = Path(root) / "strata-test.json"
            recipe.write_text(json.dumps(cfg), encoding="utf8")
            def respond(req, *args, **kwargs):
                self.assertTrue(req.full_url.endswith("/" + name))
                result = io.BytesIO(data)
                result.status = 200
                result.headers = {"Content-Length":str(len(data))}
                return result
            with patch.object(setup, "_urlopen", respond), patch.object(setup, "_open_net", respond), \
                    patch.object(setup, "file_pin", return_value=pin), \
                    patch.object(family, "pin_of", return_value=pin), patch.object(family, "size_of", return_value=len(data)), \
                    patch.object(setup, "glimmer_fetch", wraps=setup.glimmer_fetch) as fetch:
                policy.fetch_draft(setup, "test", "DFlash-2")
                policy.fetch_draft(setup, "test", "DFlash-2")
                fetch.assert_called_once_with(None, name, folder, False)
                self.assertEqual((folder / name).read_bytes(), data)
                self.assertIn(pin[1], setup.mark_text(folder / name))
                self.assertEqual(model.read_bytes(), b"unchanged")
                self.assertEqual(json.loads(recipe.read_text(encoding="utf8")), cfg)

    def test_drafter_validates_installation_and_download(self):
        with tempfile.TemporaryDirectory() as root, patch.dict(os.environ, STRATA_INSTALL_DIR=root):
            folder = Path(root)
            model = folder / "weights"
            model.touch()
            args = ["--model", str(model)]
            recipe = folder / "strata-test.json"
            cfg = dict(arch="nemochonk", args=args, args_written=args)
            for overrides, model_id, name in [({}, "../test", "DMTP-5"), ({"custom": True}, "test", "DMTP-5"),
                                              ({"own_gguf_dir": root}, "test", "DMTP-5"), ({}, "test", "DSpark-3")]:
                recipe.write_text(json.dumps(dict(cfg, **overrides)), encoding="utf8")
                with self.assertRaises(ValueError):
                    policy.fetch_draft(setup, model_id, name)
            for arch, method, label in [("nemochonk", "nemochonk_fetch", "DMTP-5"), ("deepseek41", "dsv41_fetch", "DSpark-3")]:
                recipe.write_text(json.dumps(dict(cfg, arch=arch)), encoding="utf8")
                with patch.object(setup, method) as fetch, self.assertRaisesRegex(ValueError, "Incomplete"):
                    policy.fetch_draft(setup, "test", label)
                fetch.assert_called_once()

    def test_routing(self):
        self.assertEqual(policy.sources(url, ()), [ms, mirror, url])
        self.assertEqual(policy.sources(url, (ms, url)), [mirror, url])
        for other in [ms, "file://local", "https://github.com/example/release", url+"?private=1"]:
            self.assertEqual(policy.sources(other, ()), [other])
        self.assertFalse(transfer.hf_auth_headers(mirror))
        self.assertFalse(transfer.hf_auth_headers(ms))
        self.assertTrue(transfer.hf_auth_headers(url))
        urls, _, _ = setup.qwen4_repo_plan("some-file", "", 0)
        self.assertIn("modelscope", urls[0])
        self.assertTrue(urls[-1].startswith(policy.HF+"/"))

    def test_download_and_verify(self):
        for hosts in [[ms], [ms, mirror], [ms, mirror, url]]:
            seen = []
            def respond(req, *args, **kw):
                address = req.full_url
                if req.get_method() == "HEAD":
                    seen.append(address)
                if address == ms and len(hosts)>1:
                    error = HTTPError(address, 404, "Not Found", {}, None)
                    error.close()
                    raise error
                # Same length, bad hash at the mirror. Only the original has good bytes.
                body = b"x"*len(data) if address==mirror and len(hosts)==3 else data
                result = io.BytesIO(body)
                result.status = 200
                result.headers = {"Content-Length":str(len(body))}
                return result

            with tempfile.TemporaryDirectory() as root, redirect_stdout(io.StringIO()):
                setup._open_net = setup._urlopen = respond
                file = Path(root)/"model.gguf"
                setup.download(url, file, expect=pin)
                self.assertEqual(file.read_bytes(), data)
                self.assertIn(pin[1], setup.mark_text(file))
                setup.download(url, file, expect=pin)
                self.assertEqual(seen, hosts)

    def test_draft_layer(self):
        calls = []
        def run(cmd, env, check):
            calls.append((env["STRATA_SOURCE"], env["HF_ENDPOINT"], bool(env.get("HF_TOKEN"))))
            return SimpleNamespace(returncode=4 if len(calls)<3 else 0)
        adapter = SimpleNamespace(ROOT=control, run=run, download=None)
        policy.use_sources(adapter)
        adapter.run([sys.executable, str(control/"tools/mtp_fetch.py"), "fetch"], env=os.environ, check=False)
        self.assertEqual(calls, [("modelscope", policy.HF, True), ("huggingface", policy.MIRROR, False),
                                 ("huggingface", policy.HF, True)])

    @unittest.skipUnless(os.name=="nt", "bundled installer runs on Windows")
    def test_install_job(self):
        with tempfile.TemporaryDirectory() as root:
            spec, result = Path(root)/"job.json", Path(root)/"result.json"
            spec.write_text(json.dumps(dict(job="test", root=root, src=str(control), python=sys.executable,
                                            control=True, args=["--help"], result=str(result))), encoding="utf8")
            env = dict(os.environ, STRATA_CONTROL_DIR=str(control), STRATA_CONTROL_INSTALL="1",
                       STRATA_NO_ACQUIRE="1", PYTHONDONTWRITEBYTECODE="1")
            job = subprocess.run([sys.executable, policy.__file__, control/"tools/strata_mcp.py",
                                  "--install-job", spec], env=env, cwd=root, capture_output=True, timeout=25)
            self.assertEqual(job.returncode, 0, (job.stdout[-700:],job.stderr[-700:]))
            record = json.loads(result.read_bytes())
            self.assertEqual(record["exit_code"], 0)
            self.assertTrue(record["child_pid"])
            self.assertIn(b"Prism", job.stdout)


if __name__=="__main__":
    unittest.main()
