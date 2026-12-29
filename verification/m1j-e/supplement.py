"""Supplement a trusted, complete local J-E run on Darwin or Linux."""
import argparse
import json
import os
from pathlib import Path
import runpy
import statistics
import sys
import tempfile
import zipfile

import run


def child(args):
    # The OS reports the high-water mark of this exact child on reaping it.
    # An aggregate RUSAGE_CHILDREN value would include larger previous runs.
    with tempfile.TemporaryFile() as stream:
        pid = os.posix_spawnp("dotnet", ["dotnet", *map(str, args)], run.ENV,
                              file_actions=[(os.POSIX_SPAWN_DUP2, stream.fileno(), 1)])
        _, status, usage = os.wait4(pid, 0)
        run.need(os.waitstatus_to_exitcode(status) == 0, "Warm driver failed")
        stream.seek(0)
        sample = json.load(stream)
    peak = usage.ru_maxrss * (1 if sys.platform == "darwin" else 1024)
    run.need(peak > 0, "Missing child peak RSS")
    return peak, sample


def capacities(out, targets):
    codec = runpy.run_path(str(run.HERE.parent / "m1j-c3/check_guest.py"))
    trits, li = codec["trits"], codec["li"]
    halt = trits(1-13, 3) + "0"*24
    rows = []
    for pages in (729, 1458):
        # One code page, then consume every other installed page with stack.
        grow = trits(21-13, 3) + trits(-(pages-1)*729, 24)
        extra = trits(21-13, 3) + trits(-729, 24)
        for over in (False, True):
            path = out / f"capacity-{pages}-{int(over)}.tvm"
            words = [li(0, 42), grow] + ([extra] if over else []) + [halt]
            path.write_text(run.image(5, words, True), encoding="ascii")
            for installed in ([729, 1458] if pages == 729 else [1458]):
                denied = over and pages == installed
                expected = ("TRAP MemoryLimitExceeded at pc=2 steps=3" if denied else
                            f"HALT result=42 steps={len(words)}")
                for build, vm in targets.items():
                    for mode in ("host", "modeled"):
                        stdout, log = run.command(vm, "run", path, "--memory-words", installed*729,
                                                  "--metadata", mode, code=int(denied))
                        run.need(not stdout and log == expected, (path, build, mode, log))
                        rows.append(dict(image=path.name, words=installed*729, build=build, mode=mode, result=log))
    return rows


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--results", type=Path, required=True, help="Your original local run.py output tree")
    args = parser.parse_args()
    run.need(sys.platform in ("darwin", "linux"), "Requires Darwin or Linux wait4")
    d = args.results.resolve()
    report = json.loads((d / "report.json").read_text())
    artifacts = json.loads((d / "artifacts.json").read_text())
    run.need(report["fixtures"] == 77 and report["a4Differences"] == 0, "Incomplete J-E run")
    targets = {}
    for name in ("alone", "paired"):
        folder = d / name / run.M1
        run.need(run.manifest(folder) == artifacts[name + "/" + run.M1] ==
                 artifacts["alone/" + run.M1], "Publish tree changed")
        targets[name] = folder / (run.M1 + ".dll")
    driver, loop = d / "probe/Probe.dll", d / "loop.tvm"
    with zipfile.ZipFile(d / "TRIAD-M1J-E-results.zip") as z:
        run.need(loop.read_bytes() == z.read("loop.tvm"), "Loop changed")
    out = d / "TRIAD-M1J-E-supplement.json"
    run.need(not out.exists(), f"Output already exists at {out}")
    with tempfile.TemporaryDirectory() as folder:
        checks = capacities(Path(folder), targets)
    samples = []
    for i in range(report["settings"]["rounds"]):
        for name in (["paired", "alone"] if i % 2 else ["alone", "paired"]):
            for mode in ("host", "modeled"):
                peak, data = child([driver, targets[name], "HALT result=0 steps=40002",
                                    "run", loop, "--metadata", mode])
                samples.append(dict(round=i+1, build=name, mode=mode, childPeakBytes=peak, **data))
    medians = {}
    for name in targets:
        for mode in ("host", "modeled"):
            medians[name + "/" + mode] = statistics.median(
                r["childPeakBytes"] for r in samples if r["build"] == name and r["mode"] == mode)
    with out.open("x", encoding="utf-8") as f:
        json.dump(dict(platform=sys.platform, capacityChecks=checks, samples=samples,
                       medianChildPeakBytes=medians), f, indent=2)
    print(f"{len(checks)} capacity checks passed, {len(samples)} process peaks recorded")
    print(medians)
    print(out)


if __name__ == "__main__":
    main()
