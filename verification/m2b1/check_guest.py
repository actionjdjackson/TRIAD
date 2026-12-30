"""Check emitted authority and run a compiled source program in every M1 CLI mode."""
from pathlib import Path
import runpy
import tempfile

HERE = Path(__file__).resolve().parent
run = runpy.run_path(str(HERE.parent / "m2a/check_guest.py"))["run"]
codec = runpy.run_path(str(HERE.parent / "m1j-c3/check_guest.py"))
li, trits = codec["li"], codec["trits"]


def check(folder):
    image = folder / "protected array.tvm"
    run("TernaryVm", "compile", HERE / "buffer.triad", "-o", image, "--m1")
    lines = image.read_text(encoding="ascii").splitlines()
    words = lines[4:]
    if lines[:4] != ["TRIADVM 5", "profile M1", "entry 0", f"words {len(words)}"]:
        raise AssertionError(lines[:4])
    sys13 = trits(24 - 13, 3) + trits(4, 2) + "+" + "0" * 21
    expected = {li(5, service) for service in (4378, 4380, 4381, 4382, 4383)}
    seen = set()
    for i, word in enumerate(words):
        if word[:3] in (trits(18 - 13, 3), trits(19 - 13, 3)):
            raise AssertionError("raw memory operation")
        if word[:3] == sys13[:3]:
            if word != sys13 or not i or words[i - 1] not in expected:
                raise AssertionError(f"unexpected service at {i}")
            seen.add(words[i - 1])
    if seen != expected:
        raise AssertionError("missing ownership services")
    for options in [("--metadata", "host"), ("--metadata", "modeled"),
                    ("--metadata", "modeled", "--profile-metadata")]:
        result = run("TernaryVm.M1", "run", image, *options)
        if result[0] != "HALT result=42 steps=184":
            raise AssertionError(result)
        if len(options) == 3:
            fields = dict(item.split("=") for item in result[1].split()[1:])
            if fields["resident"] != "1" or int(fields["handleWrites"]) <= 0:
                raise AssertionError(fields)
        print(*options, result[0])
    fault = run("TernaryVm.M1", "run", image, "--memory-words", "1458", code=1)
    if not fault[0].startswith("TRAP MemoryLimitExceeded "):
        raise AssertionError(fault)
    print(fault[0], "(expected with two pages)")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder:
        check(Path(folder))
