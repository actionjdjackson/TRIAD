"""Exercise native spill frames with the R6B differential runner."""
import argparse
import json
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "verification/r6b"))
import run as runner


def program(body):
    return "func @f() -> ti<12> { entry: " + body + " }"


def defs(n):
    return " ".join(f"%v{i}: ti<12> = const {i+1}" for i in range(n))


def cases():
    for n in (20, 21, 22, 24, 28, 31):
        sums = " ".join(f"%s{i}: ti<12> = tadd.checked %{('v0' if i==1 else 's'+str(i-1))}, %v{i}"
                        for i in range(1, n))
        source = program(f"{defs(n)} {sums} ret %s{n-1}")
        yield f"sum{n}", source, 2*n, [n*(n+1)//2, 0], n > 21
        if n > 21:
            yield f"limit{n}", source, 2*n-1, [0, 2], True
    # Rotate parameters across register and memory homes on the back edge.
    n = 26
    args = [f"%v{i}" for i in range(n)]
    params = [f"%p{i}" for i in range(n)]
    for shift in (1, 2, 13, 25):
        rotate = params[shift:] + params[:shift]
        source = program(f"""
        {defs(n)} %one: ti<12> = const 1 %z: ti<12> = const 0
        br loop({','.join(args)}, %v2)
        loop({','.join(x+': ti<12>' for x in params)}, %left: ti<12>):
        %cmp: trit = tcmp3 %left, %z switch3 %cmp,exit,exit,body
        body: %next: ti<12> = tsub.checked %left,%one br loop({','.join(rotate)},%next)
        exit: %neg: ti<12> = tneg.checked %p25 ret %neg""")
        yield f"rotate{shift}", source, 100, [-((25+3*shift)%n+1), 0], True
    for sign in (-1, 0, 1):
        body = f"""{defs(n)} %c: trit = const {sign}
        %r: ti<12> = tselect3 %c, %v23, %v24, %v25
        br end({','.join(args)}, %r)
        end({','.join(x+': ti<12>' for x in params)}, %result: ti<12>): ret %result"""
        yield f"select{sign}", program(body), 100, [25+sign, 0], True
    for op, expected in [("tmul.checked", [650,0]), ("tdiv.checked", [1,0]),
                         ("tadd.checked", [51,0])]:
        body = f"""{defs(n)} %r: ti<12> = {op} %v25,%v24
        br end({','.join(args)}, %r)
        end({','.join(x+': ti<12>' for x in params)}, %result: ti<12>): ret %result"""
        yield op, program(body), 100, expected, True
        if op == "tadd.checked":
            yield "overflow", program(body.replace("const 26", "const 265720")), 100, [0,1], True
        if op == "tdiv.checked":
            yield "zero", program(body.replace("const 25", "const 0")), 100, [0,7], True


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("build", type=Path)
    parser.add_argument("--r2r", type=Path, default=ROOT / "TestResults/backend/R2R")
    args = parser.parse_args()
    runner.direct = (args.build / "direct").resolve(strict=True)
    runner.r2r = args.r2r.resolve(strict=True)
    runner.out = args.build.resolve() / "pressure"
    runner.out.mkdir()
    rows = []
    for name, source, budget, expected, spill in cases():
        row = runner.check((name, source, budget))
        asm = (runner.out / name / "native.tas").read_text()
        row.update(loads=asm.count("lw.t "), stores=asm.count("sw.t "))
        if row["expected"] != expected or any((row[k] > 0) != spill for k in ("loads","stores")):
            raise ValueError(row)
        rows.append(row)
        print(name, expected, row["loads"], row["stores"], flush=True)
    (runner.out / "report.json").write_text(json.dumps(rows, indent=2)+"\n")
    print(f"PASS {len(rows)} scalar pressure cases. Counts are static loads and stores.")
