"""Offline tests with the pinned Control's real hardware planners."""
import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

root = Path(__file__).resolve().parents[1]
control = root / "stage/runtime/control"
sys.path[:0] = [str(root / "runtime"), str(control), str(control / "tools")]
from strata_mcp import Strata
from strata_control import nemochonk_family, glimmer_family
from model_defaults import recommendations, extend_catalog

gpu = {"name": "NVIDIA GeForce RTX 4070 SUPER", "arch": "89", "vram_gb": 12.0,
       "usable": True, "index": 0, "vendor": "nvidia"}
hw = {"gpus": [gpu], "ram_gb": 128.0}
args = ["--model", "model.strata", "--ctx", "262144"]
base = {"args": args, "args_written": args, "drafting": "off"}
row = {"id": "nemochonk-chips-ultra", "model": "CHiPS-Ultra", "images": True, "installed": True,
       "nemochonk": {"backend": "cuda", "dmtp5": True}}


class Defaults(unittest.TestCase):
    def test_auto_uses_card_not_generic_fit_and_preserves_chosen_values(self):
        cfg = dict(base, ui_context_chosen=True, ui_resource_profile="work", ui_vision_enabled=False, parallel=3)
        data = recommendations(Strata(), hw, "nemochonk", row, cfg)
        self.assertEqual(data["values"]["ling_mtp"], "auto")
        self.assertFalse(data["draft"]["enabled"])
        self.assertNotIn("context", data)
        self.assertTrue({"parallel", "vision", "resourceProfile"}.isdisjoint(data["values"]))
        self.assertEqual(data["values"]["temperature"], 1)
        self.assertIsNone(recommendations(Strata(), hw, "nemochonk", row, dict(cfg, custom=True)))
        self.assertIsNone(recommendations(Strata(), hw, "nemochonk", row, dict(cfg, args_written=[])))

    def test_same_epoch_new_control_and_hand_edits(self):
        class Source(Strata):
            def model_table(self, hw):
                return [{"family": "nemochonk", "sizes": [dict(row)]}]

        with tempfile.TemporaryDirectory() as folder, patch.dict(os.environ, STRATA_HOME=folder):
            extend_catalog(Source)
            config = Path(folder) / ("strata-" + row["id"] + ".json")
            cfg = dict(base, state_epoch=2, sampling={"temperature": 1, "top_p": .75})
            config.write_text(json.dumps(cfg), encoding="utf-8")
            def read():
                return Source(folder).model_table(hw)[0]["sizes"][0]["prismDefaults"]
            self.assertEqual(read()["context"], nemochonk_family.DEFAULT_CONTEXT)
            with patch.dict(nemochonk_family.SAMPLING_DEFAULTS, temperature=.8, top_p=.99):
                new = read()
                self.assertEqual(new["values"]["temperature"], .8)
                self.assertNotIn("top_p", new["values"])
                self.assertEqual(json.loads(config.read_text(encoding="utf-8")), cfg)
                cfg["sampling"]["temperature"] = .4
                config.write_text(json.dumps(cfg), encoding="utf-8")
                self.assertNotIn("temperature", read()["values"])

    def test_other_families_and_empty_catalog_fallback(self):
        glimmer = recommendations(Strata(), hw, "glimmer",
            {"model": "GSQ-RCO-CHiPS-IQ2_XS", "glimmer": {"dflash": True}}, base)
        self.assertEqual(glimmer["draft"], {"name": "DFlash-2", "enabled": True, "ready": False,
                                            "bytes": glimmer_family.size_of(glimmer_family.DFLASH_FILE)})
        self.assertEqual(glimmer["values"]["glimmer_effort"], "xhigh")
        deepseek = recommendations(Strata(), hw, "deepseek41",
            {"model": "GSQ-RCO-IQ2_XXS", "dsv41": {"dspark": True, "parallel": 1}}, dict(base, mtp=False))
        self.assertNotIn("ling_mtp", deepseek["values"])
        self.assertEqual(deepseek["values"]["parallel"], 1)
        self.assertIsNone(recommendations(Strata(), hw, "unknown", row, base))


if __name__ == "__main__":
    unittest.main()
