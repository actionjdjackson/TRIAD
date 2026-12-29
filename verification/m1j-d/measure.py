"""Run the isolated M1J-D test, verify its records, then export raw samples and medians."""
import argparse
import csv
import itertools
import json
import os
from pathlib import Path
import platform
import runpy
import statistics
import subprocess

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
N, W = 8192, 729
PAGES = 1 + (3*N + W - 1)//W
STORES = dict(map=W + 2*W*W, backing=2*PAGES, handle=3*(W*W-1) + 6*W**3,
              control=7 + 5*(2**31-1) + 7*W*W + 5, sequence=PAGES, execution=66 + W**3)
GUESTS = {
    "vector": (10*N + 5, sum(i + (N-1-i) for i in range(N)), 14),
    "handle": (9, 42, 8),
    "shared": (12, 1, 11),
    "budget": (1, -42, 1),
}
VARIANTS = list(itertools.product(("host", "modeled"), (False, True)))
TRAFFIC = ["walks", "handleChecks"] + [s+k for s in STORES for k in ("Reads", "Writes")]
SPACE = [s+k for s in STORES for k in ("Reserved", "Peak", "BlockPeak")]


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def execution():
    # TryRun checks selection, halt and three fault words. Each admitted
    # instruction repeats that check, compares two wide counters, reads the
    # step pair for increment, reads PC for fetch and checks halt after success.
    gate = 1 + 1 + 3
    admitted = gate + 4 + 2 + 1 + 1
    # Other than HALT, every instruction reads PC to advance or branch.
    # A pair is read for every source and checked destination register.
    # Each data access checks stack guard and ownership via two SP reads.
    pairs = [2, 2, 3, 2, 3, 2, 2, 2, 2, 1]
    reads = gate + 4*(admitted + 1 + 2) + N*(10*(admitted + 1) + 2*sum(pairs) + 3*2) + admitted
    # Each step writes two counter words and PC or halt. Four constants
    # and eight instructions per iteration write a register pair.
    writes = 3*(10*N + 5) + 2*(4 + 8*N)
    return dict(executionReads=reads, executionWrites=writes, executionPeak=6 + 2 + 8*2 + 1)


def check(rows, rounds):
    expected = set((g, m, p, i) for g in GUESTS for m, p in VARIANTS for i in range(1, rounds+1))
    vector = runpy.run_path(str(HERE.parent / "m1j-b/check_traffic.py"))["expected"]()
    vector.update(execution())
    groups = {}
    space = {}
    for row in rows:
        g, m, p, i = (row[k] for k in ("guest", "mode", "profile", "round"))
        key = (g, m, p, i)
        require(type(p) is bool and key in expected, ("unexpected or duplicate", key))
        expected.remove(key)
        steps, result, pc = GUESTS[g]
        measured = m == "modeled" and p
        target = dict(steps=steps, result=result, pc=pc, installedPages=PAGES, pageWords=W,
                      handleLimit=W*W-1, budget=1 if g == "budget" else 100000,
                      status="VmInstructionLimit" if g == "budget" else "Success",
                      residentBefore=1+(2*N+W-1)//W if g == "vector" else 1,
                      residentAfter=PAGES if g == "vector" else 1,
                      committedAfter=PAGES if g == "vector" else 1)
        if m == "modeled":
            target.update({s+"Reserved": n for s, n in STORES.items()})
            for s in STORES:
                peak, blocks = row[s+"Peak"], row[s+"BlockPeak"]
                require(0 <= peak <= min(blocks, STORES[s]) and blocks % W == 0, (key, s))
            storage = [row[k] for k in SPACE]
            require(space.setdefault(g, storage) == storage, ("profiling changed storage", key))
        else:
            require(all(row.get(k) is None for k in SPACE), ("host storage", key))
        if measured:
            require(all(type(row[k]) is int and row[k] >= 0 for k in TRAFFIC), key)
            if g == "vector":
                target.update(vector, handleChecks=0)
            if g == "budget":
                target.update(walks=1, executionReads=5+16+5+4+1, executionWrites=5+3, executionPeak=13)
        else:
            require(all(row.get(k) is None for k in TRAFFIC), ("unexpected counters", key))
        for field, value in target.items():
            require(row[field] == value, (key, field, row[field], value))
        require(row["frequency"] > 0 and row["ticks"] >= 0 and row["allocatedBytes"] >= 0, key)
        row.update(elapsedUs=1e6*row["ticks"]/row["frequency"], instructionFetches=steps,
                   payloadLoads=2*N if g == "vector" else 0, payloadStores=N if g == "vector" else 0,
                   metadataTransfers=sum(row[s+k] for s in STORES for k in ("Reads", "Writes"))
                   if measured else None)
        groups.setdefault(key[:3], []).append(row)
    require(not expected, ("missing rows", sorted(expected)[:3]))
    summary = []
    for key, samples in sorted(groups.items()):
        fixed = [{k: v for k, v in r.items() if k not in ("round", "ticks", "elapsedUs", "allocatedBytes")}
                 for r in samples]
        require(all(r == fixed[0] for r in fixed), ("unstable counters", key))
        summary.append(dict(fixed[0], rounds=rounds,
                            medianUs=statistics.median(r["elapsedUs"] for r in samples),
                            medianAllocatedBytes=statistics.median(r["allocatedBytes"] for r in samples)))
    return summary


def traffic(summary):
    return [{k: r[k] for k in ["guest", *TRAFFIC, *SPACE]} for r in summary
            if r["mode"] == "modeled" and r["profile"]]


def export(path, rows):
    with path.open("x", encoding="utf-8", newline="") as stream:
        fields = list(dict.fromkeys(k for row in rows for k in row))
        writer = csv.DictWriter(stream, fields, lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def parse(log):
    return [json.loads(line.strip().split(None, 1)[1]) for line in log.splitlines() if line.strip().startswith("M1JD ")]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", required=True, type=Path, help="New directory for verified measurements")
    parser.add_argument("--rounds", default=8, type=int, choices=range(1, 101), metavar="1..100")
    args = parser.parse_args()
    if args.out.exists():
        parser.error("Choose a new output directory")
    cmd = ["dotnet", "test", "tests/TernaryVm.Tests", "-c", "Release", "--no-build",
           "--filter", "FullyQualifiedName~M1DifferentialMeasurementTests",
           "--logger", "console;verbosity=detailed"]
    run = subprocess.run(cmd, cwd=ROOT, env=dict(os.environ, TRIAD_M1JD_ROUNDS=str(args.rounds)),
                         text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if run.returncode:
        raise SystemExit(run.stdout)
    rows = parse(run.stdout)
    summary = check(rows, args.rounds)
    with (HERE / "traffic.csv").open(encoding="utf-8") as stream:
        baseline = list(csv.DictReader(stream))
    actual = [{k: str(v) for k, v in row.items()} for row in traffic(summary)]
    require(actual == baseline, ("traffic regression", actual, baseline))
    args.out.mkdir(parents=True)
    export(args.out / "samples.csv", rows)
    export(args.out / "summary.csv", summary)
    info = subprocess.check_output(["dotnet", "--info"], cwd=ROOT, text=True)
    (args.out / "environment.txt").write_text(platform.platform() + "\n" + info, encoding="utf-8")
    print(f"Verified {len(rows)} samples across {len(summary)} combinations in {args.out}")
    for row in traffic(summary):
        print(row["guest"], "metadata words", sum(row[k] for k in TRAFFIC[2:]))


if __name__ == "__main__":
    main()
