"""Differential execution with the original binary and experimental direct driver."""
import argparse
import concurrent.futures
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools/backend"))
from check_ternary import cases

EXP = ROOT / "tools/BackendExperiment/bin/Release/net10.0/BackendExperiment.dll"

def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()

def run(cmd, directory, log):
    p = subprocess.run(cmd, cwd=directory, timeout=300, text=True,
                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    (directory / log).write_text(p.stdout)
    if p.returncode or re.search(r"failed|undefined|unsupported|illegal|unable|error", p.stdout, re.I):
        raise ValueError(directory / log)
    return p.stdout

def reg(text, index, alias):
    values = re.findall(rf"^x{index}\s+{alias}\s+0x[0-9a-fA-F]+\s+(-?\d+)[ \t]*$", text, re.M)
    if len(values) != 1:
        raise ValueError(f"Missing or ambiguous {alias}")
    return int(values[0])

def check(case):
    name, source, budget = case
    d = out / name
    d.mkdir()
    tir = d / "input.tir"
    tir.write_text(source)
    rv, native = d / "baseline.s", d / "native.tas"
    expected = json.loads(run(["dotnet", EXP, tir, rv, str(budget)], d, "oracle.json"))
    if expected != json.loads(run(["dotnet", EXP, "--native", tir, native, str(budget)], d, "native.json")):
        raise ValueError(name)
    digest = sha(native)
    transcript = run([r2r, rv], d, "r2r.txt")
    binary, translated = transcript.split("RV32I SIMULATION\n")[1].split("REBEL-6 SIMULATION\n")
    direct_log = run([direct, native], d, "direct.txt")
    if sha(native) != digest or direct_log.count("R6B DIRECT SIMULATION") != 1:
        raise ValueError(name)
    want = [int(expected["value"]), expected["status"]]
    results = {key: [reg(s, 11, "a1"), reg(s, 3, "gp")]
               for key, s in [("rv32i", binary), ("translated", translated)]}
    results["experimentalDirect"] = [reg(direct_log, 11, "a1"), reg(direct_log, 12, "a2")]
    if (any(v != want for v in results.values()) or
        re.findall(r"^R6B exit=(-?\d+)$", direct_log, re.M) != [str(want[1])] or
        reg(direct_log, 17, "a7") != 93):
        raise ValueError((name, want, results))
    return dict(name=name, expected=want, results=results, budget=budget,
                nativeSha256=digest, rvSha256=sha(rv), sourceSha256=sha(tir))

if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("build", type=Path)
    ap.add_argument("--r2r", type=Path, default=ROOT / "TestResults/backend/R2R")
    args = ap.parse_args()
    direct = (args.build / "direct").resolve(strict=True)
    r2r = args.r2r.resolve(strict=True)
    out = args.build.resolve() / "results"
    out.mkdir()
    with concurrent.futures.ThreadPoolExecutor(max_workers=3) as pool:
        rows = list(pool.map(check, cases()))
    if len(rows) != 127:
        raise ValueError("Unexpected corpus size")
    report = dict(stockDirectVerified=False, r2rSha256=sha(r2r), directSha256=sha(direct),
                  caseCount=len(rows), traps=sum(row["expected"][1] != 0 for row in rows), cases=rows)
    (out / "report.json").write_text(json.dumps(report, indent=2)+"\n")
    print(f"PASS {len(rows)} agreement checks including {report['traps']} traps. Direct driver is experimental.")
