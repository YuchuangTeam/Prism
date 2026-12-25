"""Exercise the actual bundled Control remover on isolated generated files."""
import json
from pathlib import Path
import sys
import tempfile
import threading
from types import SimpleNamespace
import unittest

control = Path(__file__).resolve().parents[1] / "stage/runtime/control"
sys.path[:0] = [str(control), str(control / "tools")]
from strata_mcp import Strata, Tools


class Sandbox(Strata):
    def __init__(self, root):
        self.root = root
        self.lock = threading.RLock()

    def install_job(self):
        return None

    def tracked_server(self):
        return None

    def allowed(self, path):
        return self.root in path.resolve().parents


class RemovalTests(unittest.TestCase):
    def test_shared_files_removed_only_with_last_reference(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp).resolve()
            tools = SimpleNamespace(s=Sandbox(root))
            weights = root / "models"
            weights.mkdir()
            pack = weights / "draft"
            pack.mkdir()
            (pack / "conversions.json").write_text("{}")
            original = weights / "imported.gguf"
            original.write_bytes(b"user file")
            def download(name):
                path = weights / name
                path.write_bytes(b"download")
                path.with_name(name + ".done").touch()
                return path
            shared = download("shared.gguf")
            versions = ["iq3_s", "swift-iq3_s"]
            for version in versions:
                model = download(version + ".gguf")
                cfg = {"args":["--native", str(model), "--mtp", str(pack), str(original)],
                       "arch":"qwen4exp_q4_lite", "vision":{"mmproj":str(shared)}}
                (root / ("strata-" + version + ".json")).write_text(json.dumps(cfg))
            for index, version in enumerate(versions):
                plan = Tools.strata_remove(tools, model=version)["plan"]
                self.assertTrue(all(root in Path(item["path"]).resolve().parents for item in plan["remove"]))
                self.assertTrue(shared.exists())
                self.assertTrue((weights / (version + ".gguf")).exists())
                result = Tools.strata_remove(tools, model=version, confirm=True)
                self.assertEqual([], result["failed"])
                self.assertFalse((root / ("strata-" + version + ".json")).exists())
                self.assertFalse((weights / (version + ".gguf")).exists())
                self.assertFalse((weights / (version + ".gguf.done")).exists())
                self.assertEqual(shared.exists(), index == 0)
                self.assertEqual((weights / "shared.gguf.done").exists(), index == 0)
                self.assertEqual(pack.exists(), index == 0)
                self.assertEqual(original.read_bytes(), b"user file")


if __name__ == "__main__":
    unittest.main()
