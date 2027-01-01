"""Word codec, frame guards, and three-mode replay of the memory corpus."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
import re
import random
import resource
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "verification/r6b"))
from run import reg, sha

# Avoid writing core files for deliberate simulator guard failures.
resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
MODES = ("compare", "ram", "map")
COUNTS = ("reads", "writes", "spillReads", "spillWrites", "arenaReads",
          "arenaWrites", "initializedWords", "peakFrameTrytes")


def execute(binary, path, mode, folder):
    p = subprocess.run([binary, path], cwd=folder, text=True,
                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                       env={**os.environ, "R6D_MEMORY": mode}, timeout=300)
    (folder / (mode+".txt")).write_text(p.stdout)
    return p


def extract(log, mode):
    fields = re.findall(r"^R6D memory=(\w+) (.+)$", log, re.M)
    if len(fields) != 1 or fields[0][0] != mode:
        raise ValueError("Missing RAM profile")
    counts = {k: int(v) for k,v in (f.split("=") for f in fields[0][1].split())}
    if tuple(counts) != COUNTS or counts["reads"] != counts["spillReads"] + counts["arenaReads"] or counts["writes"] != counts["spillWrites"] + counts["arenaWrites"]:
        raise ValueError(counts)
    if counts["initializedWords"] > counts["writes"] or counts["initializedWords"]*4 > counts["peakFrameTrytes"]:
        raise ValueError(counts)
    exit_status = re.findall(r"^R6B exit=(-?\d+)$", log, re.M)
    steps = re.findall(r"^R6B steps=(\d+)$", log, re.M)
    value = reg(log,11,"a1")
    status = reg(log,12,"a2")
    if exit_status != [str(status)] or len(steps) != 1 or reg(log,17,"a7") != 93:
        raise ValueError("Missing exit or step count")
    return dict(value=value, status=status, steps=int(steps[0]), **counts)


def probes(binary, output):
    folder = output / "probes"
    folder.mkdir()
    # Construct full 24-trit limits using ternary arithmetic, avoiding
    # legacy LI.T's narrower immediate semantics. Check round-trips inside
    # the guest because the legacy register printer narrows values to int32.
    lines = [".text","main:","addi.t sp, sp, -20","li.t t0, 0","li.t t1, 1"]
    for _ in range(24):
        lines += ["add.t t2, t0, t0", "add.t t0, t0, t2", "add.t t0, t0, t1"]
    lines += ["sub.t t2, zero, t0", "sw.t sp, t0, 0", "sw.t sp, t2, 4",
              "li.t t3, 365", "sw.t sp, t3, 8", "li.t t4, -365", "sw.t sp, t4, 12",
              "sw.t sp, zero, 16"]
    for r, off in [("t0",0),("t2",4),("t3",8),("t4",12),("zero",16)]:
        lines += [f"lw.t t5, sp, {off}", f"beq.t t5, {r}, ok{off}", "jal.t zero, bad", f"ok{off}:"]
    lines += ["sw.t sp, t2, 0","lw.t t5, sp, 0","beq.t t5, t2, good",
              "bad:","li.t a1, 0","li.t a2, 1","jal.t zero, done",
              "good:","li.t a1, 1","li.t a2, 0","done:","addi.t sp, sp, 20",
              "addi.t a0, a2, 0","li.t a7, 93","ecall.t"]
    path = folder / "codec.tas"
    path.write_text("\n".join(lines)+"\n")
    results = []
    for mode in MODES:
        p = execute(binary,path,mode,folder)
        if p.returncode: raise ValueError(p.stdout)
        row = extract(p.stdout,mode)
        if [row[k] for k in ("value","status","reads","writes","initializedWords","peakFrameTrytes")] != [1,0,6,6,5,20]:
            raise ValueError(row)
        results.append(row)
    if results[1:] != results[:1]*2: raise ValueError(results)

    # Seeded full-width values with different signs in each tryte.
    rng = random.Random(60204)
    limit = (3**24-1)//2
    values = [364,365,-364,-365,265720,-265720,limit,-limit,0]
    values += [rng.randint(-limit,limit) for _ in range(128)]
    d = folder / "random"
    d.mkdir()
    p = d / "input.tas"
    lines = [".text","main:","addi.t sp, sp, -8","li.t a1, 0","li.t a2, 0",
             "li.t t6, 123","sw.t sp, t6, 4"]
    for i, number in enumerate(values):
        digits = []
        v = number
        for _ in range(24):
            v, digit = divmod(v+1,3)
            digits.append(digit-1)
        if v: raise ValueError(number)
        lines.append("li.t t0, 0")
        for digit in reversed(digits):
            lines += ["add.t t1, t0, t0","add.t t0, t0, t1",f"addi.t t0, t0, {digit}"]
        lines += ["sw.t sp, t0, 0","lw.t t2, sp, 0","lw.t t3, sp, 4",
                  f"beq.t t2, t0, value{i}","li.t a2, 1","jal.t zero, done",f"value{i}:",
                  f"beq.t t3, t6, neighbor{i}","li.t a2, 1","jal.t zero, done",f"neighbor{i}:"]
    lines += ["li.t a1, 1","done:","addi.t sp, sp, 8","addi.t a0, a2, 0","li.t a7, 93","ecall.t"]
    p.write_text("\n".join(lines)+"\n")
    for mode in MODES:
        r = execute(binary,p,mode,d)
        if r.returncode: raise ValueError(r.stdout)
        row = extract(r.stdout,mode)
        if [row[k] for k in ("value","status","reads","writes","initializedWords")] != [1,0,2*len(values),len(values)+1,2]:
            raise ValueError(row)

    # Each program must hit the named guard, never a random crash.
    cases = [
        ("unaligned", "addi.t sp, sp, -8\nsw.t sp, zero, 1", "alignment",""),
        ("outside", "addi.t sp, sp, -4\nsw.t sp, zero, 4", "address range",""),
        ("uninitialized", "addi.t sp, sp, -4\nlw.t t0, sp, 0", "uninitialized read",""),
        ("spill-arena", "addi.t sp, sp, -65536\nsw.t sp, zero, 0", "spill region",""),
        ("arena-spill", "addi.t sp, sp, -65540\naddi.t t0, sp, 0\nsw.t t0, zero, 0", "array region",""),
        ("bad-frame", "addi.t sp, sp, -1028", "stack frame",""),
        ("static-collision", "addi.t sp, sp, -65536", "stack/data collision", ".data\nreserved:\n.zero 1536000\n"),
    ]
    for name, source, reason, prefix in cases:
        d = folder / name
        d.mkdir()
        p = d / "input.tas"
        p.write_text(prefix+".text\nmain:\n"+source+"\n")
        for mode in MODES:
            result = execute(binary,p,mode,d)
            if result.returncode != 86 or "R6D reject: "+reason+"\n" not in result.stdout:
                raise ValueError((name,mode,result.stdout))
    return dict(codec=results[0], randomWords=len(values), guardCases=len(cases), guardModes=len(MODES))


def replay(build, jobs=3):
    binary = build / "direct"
    out = build / "ram"
    out.mkdir()
    probe = probes(binary,out)
    tasks = []
    for group,n in [("results",127),("pressure",22),("arrays",53),("source",25),("copies",7)]:
        report = json.loads((build/group/"report.json").read_text())
        rows = report["cases"] if group=="results" else report
        if len(rows) != n: raise ValueError(group)
        for row in rows:
            tasks.append((group,row))

    def case(task):
        group, row = task
        path = build/group/row["name"]/"native.tas"
        if sha(path) != row["nativeSha256"]: raise ValueError(path)
        folder = out/group/row["name"]
        folder.mkdir(parents=True)
        # The differential suite already executed compare mode. Reuse its
        # transcript, then independently run RAM-only and map-only for every
        # memory-using case. Scalar-only cases have no transfers to compare.
        baseline = extract((path.parent/"direct.txt").read_text(),"compare")
        if [baseline["value"],baseline["status"]] != row["expected"]:
            raise ValueError(row)
        if baseline["reads"] or baseline["writes"] or baseline["peakFrameTrytes"]:
            for mode in ("ram","map"):
                p = execute(binary,path,mode,folder)
                if p.returncode or extract(p.stdout,mode) != baseline:
                    raise ValueError((group,row["name"],mode,p.stdout))
        return dict(group=group,name=row["name"],nativeSha256=row["nativeSha256"],**baseline)

    with ThreadPoolExecutor(max_workers=jobs) as pool:
        rows = list(pool.map(case,tasks))
    report = dict(probes=probe, cases=rows,
                  memoryCases=sum(bool(r["peakFrameTrytes"]) for r in rows))
    (out/"report.json").write_text(json.dumps(report,indent=2)+"\n")
    print(f"PASS {len(rows)} RAM/map comparisons; {report['memoryCases']} independent RAM/map replays")
    print(f"PASS codec, {probe['randomWords']} words and {probe['guardCases']} guard cases in all three modes")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("build",type=Path)
    args = ap.parse_args()
    replay(args.build.resolve())
