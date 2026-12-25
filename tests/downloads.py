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
