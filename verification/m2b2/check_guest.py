"""Replay the same compiled TRIAD loop with one payload page and with none."""
from pathlib import Path
import runpy
import tempfile

HERE = Path(__file__).resolve().parent
run = runpy.run_path(str(HERE.parent / "m2a/check_guest.py"))["run"]


def check(folder):
    image = folder / "reuse.tvm"
    run("TernaryVm", "compile", HERE / "reuse.triad", "-o", image,
        "--m1", "--last-use-reclamation")
    header = image.read_text(encoding="ascii").splitlines()
    if header[:4] != ["TRIADVM 5", "profile M1", "entry 0", "words 349"]:
        raise AssertionError(header[:4])
    spill = folder / "four owners.tvm"
    run("TernaryVm", "compile", HERE / "spill.triad", "-o", spill,
        "--m1", "--last-use-reclamation")
    codec = runpy.run_path(str(HERE.parent / "m1j-c3/check_guest.py"))
    words = spill.read_text(encoding="ascii").splitlines()[4:]
    sys13 = codec["trits"](24 - 13, 3) + codec["trits"](4, 2) + "+" + "0" * 21
    selectors = {words[i - 1] for i, word in enumerate(words) if i and word == sys13}
    if not all(codec["li"](5, n) in selectors for n in (4394, 4395, 4396)):
        raise AssertionError("missing spill services")
    for flags in [("--metadata", "host"), ("--metadata", "modeled"),
                  ("--metadata", "modeled", "--profile-metadata")]:
        result = run("TernaryVm.M1", "run", spill, "--memory-words", "2187", *flags)
        if result[0] != "HALT result=42 steps=424":
            raise AssertionError(result)
        if len(flags) == 3:
            fields = dict(item.split("=") for item in result[1].split()[1:])
            if fields["resident"] != "1" or fields["handlePeak"] != "28":
                raise AssertionError(fields)
        print(*flags, "spill", result[0])
        for pages in (3, 2):
            result = run("TernaryVm.M1", "run", image, "--memory-words", str(729 * pages),
                         *flags, code=0 if pages == 3 else 1)
            expected = ("HALT result=8256 steps=39443" if pages == 3
                        else "TRAP MemoryLimitExceeded at pc=58 steps=48")
            if result[0] != expected:
                raise AssertionError(result)
            if pages == 3 and len(flags) == 3:
                fields = dict(item.split("=") for item in result[1].split()[1:])
                if fields["resident"] != "1" or fields["handlePeak"] != "14":
                    raise AssertionError(fields)
            print(*flags, f"pages={pages}", result[0])


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder:
        check(Path(folder))
