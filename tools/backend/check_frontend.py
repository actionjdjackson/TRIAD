#!/usr/bin/env python3
"""Offline source-language checks using already-built, pinned backend tools."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
from run_experiment import ROOT, PIN as R2R_PIN, run
from check_native import PIN as WORKBENCH_PIN


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--output", type=Path, default=ROOT / "TestResults/frontend-control")
    args = parser.parse_args()
    cli = ROOT / "src/TRIAD.Cli/bin/Release/net10.0/triad.dll"
    workbench = ROOT / ".external/ternary-workbench"
    wb = workbench / "TernaryWorkbench/src/TernaryWorkbench.Cli/bin/Release/net10.0/TernaryWorkbench.Cli.dll"
    r2r_root = ROOT / ".external/RV32IToREBEL"
    r2r = ROOT / "TestResults/backend/R2R"
    for directory, pin in [(workbench, WORKBENCH_PIN), (r2r_root, R2R_PIN)]:
        if run(["git", "-C", directory, "rev-parse", "HEAD"]).strip() != pin:
            raise RuntimeError(f"Unexpected upstream revision: {directory}")
        if run(["git", "-C", directory, "status", "--porcelain", "--untracked-files=no"]).strip():
            raise RuntimeError(f"Modified upstream source: {directory}")
    for path in [cli, wb, r2r]:
        if not path.is_file():
            raise RuntimeError(f"Build the documented backend tools first: missing {path}")
    sources = [(name, (ROOT / f"examples/triad/{name}.triad").read_text(), value)
               for name, value in [("sum", 55), ("diamond", -1), ("polarity", 7), ("lazy-selection", 1), ("boolean", 1), ("algebra", -1), ("updates", 55), ("reaction-direction", 1), ("scalar-arithmetic", -3)]]
    for sign in [-1, 0, 1]:
        sources.append((f"select-{sign}", f"func main() -> ti<2> {{ let s: trit = {sign}; return s : -4 : 0 : +4; }}", sign * 4))
        sources.append((f"activate-{sign}", f"func main() -> bool {{ let s: trit = {sign}; var b: bool = false; if s {{ b = true; }} return b; }}", int(sign != 0)))
    sources.append(("bool-equal", "func main() -> bool { return true == false; }", 0))
    output = args.output.resolve(); output.mkdir(parents=True, exist_ok=True)
    results = []

    def wb_command(command, source):
        p = subprocess.run([args.dotnet, str(wb), "rebel6", command, "-"], input=source,
                           capture_output=True, text=True, timeout=20)
        if p.returncode or p.stderr.strip():
            raise RuntimeError(p.stdout + p.stderr)
        return p.stdout

    for name, source, expected in sources:
        directory = output / name; directory.mkdir(exist_ok=True)
        path = directory / "input.triad"; path.write_text(source)
        reference = run([args.dotnet, cli, "run", path]).strip()
        value = reference.split(" : ")[0]
        actual = {"true": 1, "false": 0}.get(value)
        if actual is None: actual = int(value)
        if actual != expected: raise AssertionError(f"{name}: reference {reference} != {expected}")
        for command, filename in [("emit-tir", "lowered.tir"), ("emit-r2r", "baseline.s"), ("emit-native", "native.tas")]:
            (directory / filename).write_text(run([args.dotnet, cli, command, path]))
        native = (directory / "native.tas").read_text()
        machine = wb_command("asm", native)
        words = machine.splitlines()
        if not words or any(not re.fullmatch(r"[-+0]{32}", w) for w in words):
            raise AssertionError(f"{name}: invalid machine words")
        decoded = wb_command("dis", machine)
        if wb_command("asm", decoded).splitlines() != words:
            raise AssertionError(f"{name}: native encoding round trip mismatch")
        (directory / "machine.trits").write_text(machine)
        (directory / "decoded.tas").write_text(decoded)
        transcript = run([r2r, directory / "baseline.s"], cwd=directory, timeout=10, include_stderr=True)
        (directory / "simulator.txt").write_text(transcript)
        if re.search(r"failed|undefined|unsupported|illegal|unable|error", transcript, re.I):
            raise AssertionError(f"{name}: upstream diagnostic")
        for target in ["RV32I", "REBEL-6"]:
            segment = transcript.split(target + " SIMULATION\n")[1].split("REBEL-6 SIMULATION\n")[0]
            def register(abi):
                match = re.search(rf"^x\d+\s+{abi}\s+0x[0-9a-fA-F]+\s+(-?\d+)\s*$", segment, re.M)
                if not match: raise AssertionError(f"{name}: no {target} {abi}")
                return int(match[1])
            if (register("gp"), register("a1")) != (0, expected):
                raise AssertionError(f"{name}: {target} result mismatch")
        results.append({"name": name, "sourceSha256": hashlib.sha256(source.encode()).hexdigest(),
                        "reference": reference, "rv32iMatched": True, "r2rRebel6Matched": True,
                        "nativeAssembled": True, "nativeEncodingRoundTrip": True, "nativeExecuted": False})
    report = {"r2rRevision": R2R_PIN, "workbenchRevision": WORKBENCH_PIN,
              "r2rBinarySha256": hashlib.sha256(r2r.read_bytes()).hexdigest(),
              "compilerSha256": {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted((ROOT / "src/TRIAD.Compiler").glob("*.cs"))},
              "cases": results}
    (output / "report.json").write_text(json.dumps(report, indent=2) + "\n")
    print(f"PASS: {len(results)} source programs matched both R2R simulators and assembled natively; native execution untested.")


if __name__ == "__main__":
    main()
