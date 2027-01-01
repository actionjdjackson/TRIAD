"""Emit both targets and audit explicit register indices. No external simulator required."""
import collections
import concurrent.futures
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools/backend"))
from check_ternary import cases

CLI = ROOT / "src/TRIAD.Cli/bin/Release/net10.0/triad.dll"
aliases = ("zero ra sp gp tp t0 t1 t2 s0 s1 a0 a1 a2 a3 a4 a5 a6 a7 "
           "s2 s3 s4 s5 s6 s7 s8 s9 s10 s11 t3 t4 t5 t6").split()
numbers = {name: i for i, name in enumerate(aliases)}
numbers["fp"] = 8


def audit(case):
    name, source, budget = case
    with tempfile.TemporaryDirectory() as tmp:
        path = Path(tmp) / "input.tir"
        path.write_text(source, encoding="utf8")
        def emit(mode):
            asm = subprocess.run(["dotnet", CLI, mode, path, str(budget), "--tir"],
                                 check=True, text=True, capture_output=True, timeout=30).stdout
            if not asm.strip():
                raise ValueError(name)
            return asm
        rv = emit("emit-r2r")
        asm = emit("emit-native")
    regs, ops = set(), set()
    for raw in asm.lower().splitlines():
        line = raw.split("#")[0].strip()
        if not line or line.startswith(".") or line.endswith(":"):
            continue
        ops.add(line.split()[0])
        for word in re.findall(r"[a-z][a-z0-9]*", line):
            if word in numbers:
                regs.add(numbers[word])
            elif re.fullmatch(r"x[0-9]+", word):
                regs.add(int(word[1:]))
    if not regs or 3 in regs or 4 in regs or max(regs) > 364 or "ecall.t" not in ops:
        raise ValueError((name, regs, ops))
    return dict(name=name, registers=sorted(regs), highest=max(regs),
                mnemonics=sorted(ops), rv32Lines=len(rv.splitlines()))


if __name__ == "__main__":
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        rows = list(pool.map(audit, cases()))
    print(json.dumps(dict(cases=len(rows), highestIndexHistogram=dict(collections.Counter(
        r["highest"] for r in rows)), aboveX40=sum(r["highest"] > 40 for r in rows),
        aboveX13=sum(r["highest"] > 13 for r in rows),
        mnemonics=sorted({m for r in rows for m in r["mnemonics"]}),
        nativeExecuted=False, rows=rows), indent=2))
