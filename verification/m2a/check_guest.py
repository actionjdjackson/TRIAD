"""Check both public CLI boundaries after a Release build."""
from pathlib import Path
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
TOOLS = HERE.parents[1] / "tools"


def run(name, *args, code=0):
    app = TOOLS / name / "bin/Release/net10.0" / (name + ".dll")
    p = subprocess.run(["dotnet", app, *args], text=True, capture_output=True, timeout=30)
    if p.returncode != code or p.stdout:
        raise AssertionError(p)
    return p.stderr.splitlines()


def check(folder):
    image = folder / "sum test.tvm"
    source = HERE / "sum.triad"
    compile_args = ("TernaryVm", "compile", source, "-o", image, "--m1")
    run(*compile_args)
    original = image.read_bytes()
    if not original.startswith(b"TRIADVM 5\nprofile M1\n"):
        raise AssertionError("missing M1 profile")
    for flag in ["--expanded-v5", "--expanded-v6", "--managed-heap", "--m1"]:
        run(*compile_args, flag, code=2)
    denied = folder / "array.triad"
    denied.write_text("var a: [ti<12>] = [1,2]; a.push(3); return a[0];", encoding="ascii")
    run("TernaryVm", "compile", denied, "-o", image, "--m1", code=2)
    if image.read_bytes() != original:
        raise AssertionError("failed compile changed output")
    for options in [("--metadata", "host"), ("--metadata", "modeled"),
                    ("--metadata", "modeled", "--profile-metadata")]:
        lines = run("TernaryVm.M1", "run", image, *options)
        if lines[0] != "HALT result=300 steps=1171":
            raise AssertionError(lines)
        if len(options) == 3 and not lines[1].startswith("METADATA mode=modeled "):
            raise AssertionError(lines)
        print(*options, lines[0])
    run(*compile_args, "--tir-budget", "1")
    if not run("TernaryVm.M1", "run", image, code=1)[0].startswith("TRAP TirInstructionLimit "):
        raise AssertionError("TIR budget was not enforced")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder:
        check(Path(folder))
