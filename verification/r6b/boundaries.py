"""Build (3**24-1)/2 from 24 balanced digits and check both wrap directions."""
from pathlib import Path
import sys
from run import run, reg

def verify(build):
    directory = build / "boundaries"
    directory.mkdir()
    lines = [".text", "main:", "li.t t0, 0", "li.t t1, 1"]
    for _ in range(24):
        lines += ["add.t t2, t0, t0", "add.t t0, t0, t2", "add.t t0, t0, t1"]
    lines += ["sub.t t2, zero, t0", "add.t a1, t0, t0", "sub.t a2, t2, t0",
              "li.t a0, 0", "li.t a7, 93", "ecall.t"]
    path = directory / "wrap.tas"
    path.write_text("\n".join(lines)+"\n")
    log = run([build / "direct", path], directory, "wrap.txt")
    if (reg(log, 11, "a1"), reg(log, 12, "a2")) != (-1, 1) or "R6B exit=0\n" not in log:
        raise ValueError(log)
    print("PASS 24-trit double maximum and minimum minus maximum")

if __name__ == "__main__":
    verify(Path(sys.argv[1]).resolve())
