"""Fixed expectations plus interpreter, RV32I, translated and direct REBEL-6."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "verification/r6b"))
import run as runner


def cases():
    yield ("sum", Path(__file__).with_name("sum.tir").read_text(), 100), [120, 0]
    def case(name, body, value=0, status=0, ty="ti<12>", budget=100):
        return (name, f"func @f() -> {ty} {{ entry: {body} }}", budget), [value, status]

    def alloc(n=3, ty="ti<12>"):
        return f"%n: ti<12> = const {n} %b: buf<{ty}> = mem.alloc %n "

    for ty, v in [("bool", 1), ("trit", -1)] + [(f"ti<{i}>", (-1)**i*((3**i-1)//2)) for i in range(1,13)]:
        label = ty.replace("<", "").replace(">", "")
        prefix = alloc(3, ty) + f"%i: ti<2> = const 2 %v: {ty} = const {v} "
        read = f"%r: {ty} = mem.load %b, %i ret %r"
        yield case("zero-"+label, prefix + read, ty=ty)
        yield case("last-"+label, prefix+"mem.store %b, %i, %v "+read, v, ty=ty)

    for n, i in [(0,0), (2,-1), (3,3), (3,265720)]:
        pre = alloc(n) + f"%i: ti<12> = const {i} "
        yield case(f"read-{n}-{i}", pre+"%r: ti<12> = mem.load %b, %i ret %r", status=10)
        yield case(f"write-{n}-{i}", pre+"mem.store %b, %i, %n ret %n", status=10)
    for n, status in [(-1,8), (0,0), (1,0), (6384,0), (6385,9), (265720,9)]:
        yield case(f"length-{n}", alloc(n)+"%r: ti<12> = mem.len %b ret %r", 0 if status else n, status)
    yield case("narrow", alloc()+"%r: ti<1> = mem.len %b ret %r", status=1, ty="ti<1>")
    yield case("cumulative", alloc(3193)+"%q: buf<trit> = mem.alloc %n ret %n", status=9)
    yield case("header-limit", "%n: ti<12> = const 0 br loop loop: %b: buf<trit> = mem.alloc %n br loop",
               status=9, budget=20004)
    yield case("early-budget", alloc(-1)+"ret %n", status=2, budget=1)
    yield case("overwrite", alloc()+"%i: ti<12> = const 0 mem.store %b, %i, %n mem.store %b, %i, %i "
               "%r: ti<12> = mem.load %b, %i ret %r")
    for sign in (-1,0,1):
        yield case(f"alias{sign}", alloc()+f"""
            %q: buf<ti<12>> = mem.alloc %n %c: trit = const {sign}
            %i: ti<12> = const 0 %v: ti<12> = const 42
            %a: buf<ti<12>> = tselect3 %c, %b, %q, %b
            br write(%a)
            write(%p: buf<ti<12>>): mem.store %p, %i, %v
            %x: ti<12> = mem.load %b, %i %y: ti<12> = mem.load %q, %i
            %r: ti<12> = tsub.checked %x, %y ret %r""", 42 if sign else -42)
    yield case("loop-fresh", alloc(1)+"""
        %i: ti<12> = const 0 %stop: ti<12> = const 4
        br loop(%b,%i)
        loop(%old: buf<ti<12>>, %j: ti<12>):
        %fresh: buf<ti<12>> = mem.alloc %n
        %before: ti<12> = mem.load %old, %i
        %z: ti<12> = mem.load %fresh, %i
        %s: ti<12> = tadd.checked %before, %z
        %v: ti<12> = tadd.checked %s, %n mem.store %fresh, %i, %v
        %next: ti<12> = tadd.checked %j, %n
        %cmp: trit = tcmp3 %next, %stop switch3 %cmp,again,done,done
        again: br loop(%fresh,%next)
        done: %r: ti<12> = mem.load %fresh, %i ret %r""", 4)
    live = range(24)
    defs = " ".join(f"%v{i}: ti<12> = const {i}" for i in live)
    args = ",".join(f"%v{i}" for i in live)
    params = ",".join(f"%p{i}: ti<12>" for i in live)
    yield case("spilled", defs+" "+alloc()+f"""
        %idx: ti<12> = const 1 %val: ti<12> = const 81
        mem.store %b, %idx, %val br end({args}, %b, %idx)
        end({params}, %alias: buf<ti<12>>, %index: ti<12>):
        %loaded: ti<12> = mem.load %alias, %index
        %sum: ti<12> = tadd.checked %loaded, %p23 ret %sum""",104)


def check(item):
    case, want = item
    row = runner.check(case)
    if row["expected"] != want:
        raise ValueError((row, want))
    if row["name"] == "spilled":
        asm = (runner.out / "spilled/native.tas").read_text()
        if "sw.t sp," not in asm or "lw.t x55, sp," not in asm:
            raise ValueError("No spills exercised")
    return row


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("build", type=Path)
    parser.add_argument("--r2r", type=Path, default=ROOT / "TestResults/backend/R2R")
    args = parser.parse_args()
    runner.direct = (args.build / "direct").resolve(strict=True)
    runner.r2r = args.r2r.resolve(strict=True)
    runner.out = args.build.resolve() / "arrays"
    runner.out.mkdir()
    with ThreadPoolExecutor(max_workers=3) as pool:
        rows = list(pool.map(check, cases()))
    (runner.out / "report.json").write_text(json.dumps(rows, indent=2)+"\n")
    print(f"PASS {len(rows)} array cases including {sum(r['expected'][1]!=0 for r in rows)} expected traps")
