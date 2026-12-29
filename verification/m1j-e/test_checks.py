"""Small negative controls for the P5 evidence checks."""
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
import run


class Checks(unittest.TestCase):
    def test_artifacts_detect_changed_and_added_bytes(self):
        with TemporaryDirectory() as d:
            folder = Path(d)
            app = folder / "entry.dll"
            app.write_bytes(b"one")
            initial = run.manifest(folder)
            app.write_bytes(b"two")
            self.assertNotEqual(initial, run.manifest(folder))
            app.write_bytes(b"one")
            (folder / "legacy.dll").write_bytes(b"one")
            self.assertNotEqual(initial, run.manifest(folder))

    def test_shape_requires_dispatch_and_retains_calls_and_code_size(self):
        sample = "".join("; Assembly listing for method " + name +
                         "():int (FullOpts)\n       mov rax, 0x12340000\n"
                         "       call [Triad.Test:Step()]\n; Total bytes of code 42\n"
                         for name in ("M1Cli:MainEntry", "Triad.TernaryVm.M1.M1Processor:TryRun",
                                      "Triad.TernaryVm.M1.M1Processor:TryStep"))
        shape = run.code_shape(sample)
        self.assertEqual(shape, run.code_shape(sample.replace("0x12340000", "0x24680000")))
        for old, new in (("mov ", "add "), ("Test:Step", "Test:Legacy"), ("code 42", "code 43")):
            self.assertNotEqual(shape, run.code_shape(sample.replace(old, new)))
        with self.assertRaises(RuntimeError):
            run.code_shape(sample.replace("TryStep", "LegacyStep"))

    def test_profile_or_assembly_differences_block_the_trace(self):
        with TemporaryDirectory() as d:
            root = Path(d)
            targets = [root / name / "M1" / "app.dll" for name in ("alone", "paired")]

            def fake(vm, *args, env):
                Path(env["TRIAD_MODULE_LOG"]).write_text("Probe\nTernaryVm.M1\nTernaryVm.M1.Core\n" +
                                                         (extra if vm == targets[1] else ""))
                Path(env["DOTNET_JitStdOutFile"]).write_text("sample")
                return b"", "HALT\nMETADATA mode=modeled reads=" + (value if vm == targets[1] else "1")

            with patch.object(run, "command", fake), patch.object(run, "code_shape", return_value={}):
                extra, value = "", "1"
                run.trace(root, targets, "control", "image", "HALT")
                for extra, value in [("TernaryVm.Core\n", "1"), ("", "2")]:
                    with self.assertRaises(RuntimeError):
                        run.trace(root, targets, "control", "image", "HALT")
