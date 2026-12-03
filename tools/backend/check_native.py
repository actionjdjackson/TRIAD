#!/usr/bin/env python3
"""Check native TIR output with pinned Workbench. Does NOT execute native code."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
from run_experiment import ROOT, cases, run

PIN = "4ed77bb8f2123a1556ae6f321a1f7e7c41286a62"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workbench-root", type=Path, default=ROOT / ".external/ternary-workbench")
    parser.add_argument("--output", type=Path, default=ROOT / "TestResults/native")
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    upstream, output = args.workbench_root.resolve(), args.output.resolve()
    revision = run(["git", "-C", upstream, "rev-parse", "HEAD"]).strip()
    if revision != PIN or run(["git", "-C", upstream, "status", "--porcelain", "--untracked-files=no"]).strip():
        raise RuntimeError(f"Requires unmodified Workbench at {PIN}")
    cli_project = upstream / "TernaryWorkbench/src/TernaryWorkbench.Cli"
    run([args.dotnet, "build", cli_project, "-c", "Release", "-m:1", "-p:UseSharedCompilation=false"])
    run([args.dotnet, "build", ROOT / "tools/BackendExperiment", "-c", "Release", "--no-restore", "-m:1", "-p:UseSharedCompilation=false"])
    cli = cli_project / "bin/Release/net10.0/TernaryWorkbench.Cli.dll"
    emitter = ROOT / "tools/BackendExperiment/bin/Release/net10.0/BackendExperiment.dll"
    output.mkdir(parents=True, exist_ok=True)

    def assemble(source):
        p = subprocess.run([args.dotnet, str(cli), "rebel6", "asm", "-"], input=source,
                           text=True, capture_output=True, timeout=20)
        if p.returncode or p.stderr.strip():
            raise RuntimeError(f"Assembly failed: {p.stdout}\n{p.stderr}")
        words = p.stdout.splitlines()
        if not words or any(not re.fullmatch(r"[-+0]{32}", word) for word in words):
            raise AssertionError(f"Expected 32-trit instruction words: {p.stdout[:200]}")
        return words

    results = []
    for name, source, limit in cases():
        directory = output / name
        directory.mkdir(exist_ok=True)
        tir, assembly = directory / "input.tir", directory / "native.tas"
        tir.write_text(source)
        oracle = json.loads(run([args.dotnet, emitter, "--native", tir, assembly, limit]))
        emitted = assembly.read_text()
        instructions = [line for line in emitted.splitlines() if line and not line.startswith(".") and not line.endswith(":")]
        if any(not line.split()[0].endswith(".t") for line in instructions):
            raise AssertionError(f"{name}: non-native instruction emitted")
        words = assemble(emitted)
        if len(words) != len(instructions):
            raise AssertionError(f"{name}: expected one word per emitted instruction")
        dis = subprocess.run([args.dotnet, str(cli), "rebel6", "dis", "-"], input="\n".join(words),
                             text=True, capture_output=True, timeout=20)
        if dis.returncode or dis.stderr.strip() or assemble(dis.stdout) != words:
            raise AssertionError(f"{name}: encoding/disassembly round trip failed: {dis.stderr}")
        (directory / "decoded.tas").write_text(dis.stdout)
        (directory / "machine.trits").write_text("\n".join(words) + "\n")
        results.append({"name": name, "sourceSha256": hashlib.sha256(source.encode()).hexdigest(),
                        "assemblySha256": hashlib.sha256(emitted.encode()).hexdigest(),
                        "machineSha256": hashlib.sha256("\n".join(words).encode()).hexdigest(),
                        "instructionWords": len(words), "referenceInterpreter": oracle,
                        "assembled": True, "encodingRoundTrip": True, "nativeExecuted": False})
    # Ensure the checker actually rejects bad assembly instead of accepting empty output.
    try:
        assemble("not_a_native_instruction X1, X2\n")
    except RuntimeError:
        pass
    else:
        raise AssertionError("Workbench unexpectedly accepted invalid assembly")
    report = {"workbenchRevision": revision, "nativeExecuted": False,
              "validation": "assembly and 32-trit encoding only; interpreter results are expectations",
              "dotnetSdk": run([args.dotnet, "--version"]).strip(),
              "backendSha256": hashlib.sha256((ROOT / "src/TIR.Core/NativeRebel6Backend.cs").read_bytes()).hexdigest(),
              "cases": results}
    (output / "report.json").write_text(json.dumps(report, indent=2) + "\n")
    print(f"PASS: {len(results)} native programs assembled; native execution NOT tested. {output / 'report.json'}")


if __name__ == "__main__":
    main()
