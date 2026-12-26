"""Read each installed build's recommendations from the running Control.

This runs inside the existing catalog request. It never invokes setup, fetches
weights or changes the install recipes. An older Control can omit any field.
"""
from importlib import import_module
import json
import os
from pathlib import Path
import sys


FAMILIES = {
    "nemochonk": "nemochonk", "glimmer": "glimmer", "deepseek41": "dsv41",
    "qwen4-35b-a3b": "qwen4", "ling-3.2-air": "ling32",
    "inkling-2-mini": "inkling", "hy4-flash": "hy4",
}
FLASH = {"qwen", "swift", "gyro", "unsloth", "coder", "nvfp4"}
SIDECARS = {
    "nemochonk": ("DMTP-5", "DMTP5_FILE", "nemochonk_dmtp5"),
    "glimmer": ("DFlash-2", "DFLASH_FILE", "glimmer_draft"),
    "dsv41": ("DSpark-3", "DSPARK_FILE", "dsv41_dspark"),
}


def sidecar_ready(module, cfg, name, key):
    # The host accepts the configured path or the standard file next to --model.
    args = cfg.get("args") or []
    try:
        path = Path(cfg[key]) if cfg.get(key) else Path(args[args.index("--model") + 1]).with_name(name)
        return path.is_absolute() and path.is_file() and path.stat().st_size == module.size_of(name)
    except (IndexError, ValueError, OSError, TypeError):
        return False


def recommendations(source, hw, family, row, cfg):
    from strata_control import default_context, state_epoch
    if cfg.get("custom") or not state_epoch.untouched(cfg):
        return None
    kind = FAMILIES.get(family)
    if not kind and family not in FLASH:
        return None
    module = import_module("strata_control." + kind + "_family") if kind else None
    build = row["model"]
    cards = source.engine_gpus(hw)
    ram = hw.get("ram_gb")
    fit = row.get(kind) or {}
    if kind == "dsv41" and not fit:
        fit = source.dsv41_fit_row(build, ram, cards) or {}
    contexts = fit.get("contexts") or getattr(module, "CONTEXTS", None)
    context = fit.get("context") or getattr(module, "DEFAULT_CONTEXT", None) or default_context.pick(contexts)
    values = {}
    result = {"values": values, "contexts": contexts}
    user = cfg.get("user_args") or []
    if not cfg.get("ui_context_chosen") and not any(k in user for k in ("--ctx", "--max-ctx", "--max-context")):
        result["context"] = context
    if not cfg.get("ui_vision_chosen") and "ui_vision_enabled" not in cfg and row.get("images"):
        values["vision"] = getattr(module, "DEFAULT_VISION", True)
    if not cfg.get("ui_resource_profile"):
        values["resourceProfile"] = getattr(module, "DEFAULT_RESOURCE_PROFILE", "performance")
    if kind in SIDECARS:
        effort = {"nemochonk": "nemo_effort", "dsv41": "dsv41_effort", "glimmer": "glimmer_effort"}[kind]
        if "reasoning_effort" not in cfg:
            values[effort] = module.DEFAULT_REASONING
        if "parallel" not in cfg and "--parallel" not in user:
            values["parallel"] = fit.get("parallel") or module.DEFAULT_PARALLEL
        # Only expose the sampling options written by this family's setup.
        sample = module.SAMPLING_DEFAULTS
        if kind == "nemochonk":
            sample = {k: sample[k] for k in ("temperature", "top_p", "min_p")}
        values.update(sample)
        enabled = fit.get("dflash" if kind == "glimmer" else "dspark")
        if kind == "nemochonk" and cards and ram:
            from strata_control import nemochonk_fit
            # The generic catalog fit may lack the architecture. Ask the actual
            # card-aware planner with the saved context and physical VRAM.
            ctx = next((int(cfg["args"][i+1]) for i, arg in enumerate(cfg["args"]) if arg == "--ctx"), context)
            enabled = nemochonk_fit.default_drafting(
                build, cards, ram, backend=fit.get("backend") or "cuda",
                unified=bool(fit.get("unified")), vision=cfg.get("ui_vision_enabled", True), ctx=ctx)
        if cards and isinstance(enabled, bool):
            label, attr, key = SIDECARS[kind]
            ready = sidecar_ready(module, cfg, getattr(module, attr), key)
            result["draft"] = {"name": label, "enabled": enabled, "ready": ready,
                               "bytes": module.size_of(getattr(module, attr))}
            # A path generated at setup is not an explicit On. The shared
            # drafting=off in standalone configs refers to the Qwen draft pack.
            if cfg.get("mtp") is None and not (kind == "dsv41" and cfg.get("drafting") == "off"):
                values["ling_mtp"] = "auto"
    elif kind == "qwen4":
        if cfg.get("thinking") == cfg.get("ui_thinking_written"):
            values["effort"] = module.DEFAULT_EFFORT
        if not cfg.get("qwen4_loop") and "--loop" not in user and "--loop-adapter" not in user:
            values["q4_loop"] = "on" if module.DEFAULT_LOOP else "off"
    elif kind == "ling32" and "thinking" not in cfg:
        values["thinking"] = module.DEFAULT_THINKING
    return result


def keep_edits(cfg, proposed, original):
    """Remember only values we have seen matching Control's generated ones.

    Sampling and Qwen4 effort can be copied into the install recipe by setup
    itself. Only migrate a populated field if we recognize the original. A
    different value in an older or hand-edited recipe is left alone.
    """
    saved = dict(cfg.get("sampling") or {})
    saved["effort"] = cfg.get("effort")
    for key in ("effort", "temperature", "top_p", "top_k", "min_p", "repetition_penalty", "seed"):
        if key not in proposed or saved.get(key) is None:
            continue
        if saved[key] == proposed[key]:
            original[key] = saved[key]
        elif saved[key] != original.get(key):
            del proposed[key]


def extend_catalog(strata):
    original = strata.model_table

    def model_table(source, hw):
        rows = original(source, hw)
        try:
            paths = {p.stem.removeprefix("strata-"): p for p in source.configs()}
        except OSError:
            return rows
        cache = Path(os.environ["STRATA_HOME"]) / "model-defaults.json"
        try:
            history = json.loads(cache.read_text(encoding="utf-8"))
            if not isinstance(history, dict):
                history = {}
        except (OSError, ValueError):
            history = {}
        before = json.dumps(history, sort_keys=True)
        history = {k: v for k, v in history.items() if k in paths and isinstance(v, dict)}
        for group in rows:
            for row in group.get("sizes", []):
                path = paths.get(row.get("id"))
                if not path or not row.get("installed"):
                    continue
                try:
                    cfg = source.read_config(path)
                    info = recommendations(source, hw or {}, group["family"], row, cfg)
                    if info:
                        keep_edits(cfg, info["values"], history.setdefault(row["id"], {}))
                        row["prismDefaults"] = info
                except Exception as error:
                    # A changed planner API must not make other builds disappear.
                    print(f"Model defaults unavailable for {group.get('family')}: {type(error).__name__}", file=sys.stderr)
        after = json.dumps(history, sort_keys=True)
        if after != before:
            try:
                from strata_control.atomic import write_text
                write_text(cache, after)
            except (ImportError, OSError):
                print("Model defaults history unavailable", file=sys.stderr)
        return rows

    strata.model_table = model_table
