"""Exercise copy budgets, overlapping lifetimes, spills and checked indices."""
import argparse
import json
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "verification/r6b"))
import run as runner


def cases():
    for n in (0, 3192, 3193):
        yield f"copy{n}", f"""%n: ti<40> = const {n}
            %b: buf<trit> = mem.alloc %n %c: buf<trit> = mem.copy %b
            %l: ti<12> = mem.len %c ret %l""", ([n, 0] if n <= 3192 else [0, 9])
    yield "header", """%n: ti<40> = const 0 %b: buf<trit> = mem.alloc %n br loop
        loop: %q: buf<trit> = mem.copy %b br loop""", [0, 9]
    yield "narrow", """%n: ti<40> = const 265720 %one: ti<40> = const 1
        %len: ti<40> = const 3 %b: buf<trit> = mem.alloc %len
        %big: ti<40> = tadd.checked %n, %one
        %r: ti<12> = tconvert.checked %big ret %r""", [0, 1]
    yield "wide-index", """%n: ti<40> = const 1 %b: buf<ti<12>> = mem.alloc %n
        %x: ti<40> = const 265720 %big: ti<40> = tadd.checked %x, %n
        %r: ti<12> = mem.load %b, %big ret %r""", [0, 10]
    defs = " ".join(f"%v{i}: ti<12> = const {i}" for i in range(24))
    args = ",".join(f"%v{i}" for i in range(24))
    params = ",".join(f"%p{i}: ti<12>" for i in range(24))
    yield "spill-copy", f"""{defs}
        %b: buf<ti<12>> = mem.alloc %v2 mem.store %b, %v1, %v20
        %c: buf<ti<12>> = mem.copy %b mem.store %c, %v1, %v23
        br end({args}, %b, %c)
        end({params}, %first: buf<ti<12>>, %second: buf<ti<12>>):
        %old: ti<12> = mem.load %first, %p1
        %new: ti<12> = mem.load %second, %p1
        %r: ti<12> = tsub.checked %new, %old ret %r""", [3, 0]


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("build", type=Path)
    parser.add_argument("--r2r", type=Path, default=ROOT / "TestResults/backend/R2R")
    args = parser.parse_args()
    runner.direct = (args.build / "direct").resolve(strict=True)
    runner.r2r = args.r2r.resolve(strict=True)
    runner.out = args.build.resolve() / "copies"
    runner.out.mkdir()
    rows = []
    for name, body, expected in cases():
        row = runner.check((name, "func @f() -> ti<12> { entry: "+body+" }", 20005))
        if row["expected"] != expected:
            raise ValueError(row)
        rows.append(row)
    (runner.out / "report.json").write_text(json.dumps(rows, indent=2)+"\n")
    print(f"PASS {len(rows)} copy and index checks")
