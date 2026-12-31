"""Run source through the TRIAD CLI, then check the exact emitted program."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "verification/r6b"))
import run as runner

CLI = ROOT / "src/TRIAD.Cli/bin/Release/net10.0/triad.dll"


def sources():
    sample = Path(__file__).with_name("sum.triad").read_text()
    yield "sum", sample, 1000, [120, 0]
    yield "limit", sample, 20, [0, 2]
    yield "snapshot", """var a: [ti<12>] = [1, 2, 3];
        var s: ti<12> = 0;
        for n in a { a[2] = 9; s += n; }
        return s + a[2];""", 1000, [15, 0]
    yield "empty", """var a: [ti<12>] = [];
        var s: ti<12> = 7; for v in a { s += v; } return s;""", 1000, [7, 0]
    yield "independent", """var a: [ti<12>] = [4, 7];
        var b: [ti<12>] = a; b[0] = 21; return b[0] - a[0];""", 1000, [17, 0]
    yield "dynamic", """var a: [ti<12>] = [1, 2, 3]; let i: ti<12> = 1;
        a[i] = 42; return a[i];""", 1000, [42, 0]
    yield "bool", "var a: [bool] = [false, true]; a[0] = a[1]; return a[0];", 1000, [1, 0]
    yield "trit", "var a: [trit] = [-1,0,1]; return a[0];", 1000, [-1, 0]
    yield "overflow", """var a: [ti<2>] = [4,1]; var s: ti<2> = 0;
        for n in a { s += n; } return s;""", 1000, [0, 1]
    for i in (-1, 2):
        prefix = "var a: [ti<12>] = [1,2]; "
        yield f"read{i}", prefix+f"return a[{i}];", 1000, [0, 10]
        yield f"write{i}", prefix+f"a[{i}] = 1; return a[0];", 1000, [0, 10]
    for width in range(1, 13):
        val = (3**width-1)//2
        yield f"width{width}", f"let a: [ti<{width}>] = [0,{val}]; return a[1];", 1000, [val, 0]


def check(item):
    name, source, budget, expected = item
    folder = runner.out / "cli" / name
    folder.mkdir(parents=True)
    path = folder / "example.triad"
    path.write_text(source)
    def emit(mode):
        return runner.run(["dotnet", CLI, mode, path, str(budget)], folder, mode+".txt")
    tir = emit("emit-tir")
    asm = emit("emit-native")
    row = runner.check((name, tir, budget))
    if row["expected"] != expected or asm != (runner.out / name / "native.tas").read_text():
        raise ValueError((name, expected, row))
    row["triadSha256"] = hashlib.sha256(source.encode()).hexdigest()
    return row


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("build", type=Path)
    parser.add_argument("--r2r", type=Path, default=ROOT / "TestResults/backend/R2R")
    args = parser.parse_args()
    runner.direct = (args.build / "direct").resolve(strict=True)
    runner.r2r = args.r2r.resolve(strict=True)
    runner.out = args.build.resolve() / "source"
    runner.out.mkdir()
    with ThreadPoolExecutor(max_workers=3) as pool:
        rows = list(pool.map(check, sources()))
    (runner.out / "report.json").write_text(json.dumps(rows, indent=2)+"\n")
    print(f"PASS {len(rows)} TRIAD source cases including {sum(r['expected'][1]!=0 for r in rows)} traps")
