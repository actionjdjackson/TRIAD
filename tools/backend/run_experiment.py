#!/usr/bin/env python3
"""Build the pinned, unmodified thesis R2R and compare both simulators with TIR."""
import argparse
import hashlib
import json
from pathlib import Path
import platform
import re
import subprocess

PIN = "b83a384804da7fd30cb35410a6a7a9adeec8a78a"
ROOT = Path(__file__).resolve().parents[2]
SPILL_BYTES = 2032


# Count static aligned stack-relative loads/stores in the scalar spill region of assembly;
# return counts and distinct slots, not dynamic traffic.
def count_static_spill_accesses(assembly):
    counts = {"loads": 0, "stores": 0, "offsets": set()}
    for line in assembly.splitlines():
        match = re.fullmatch(r"\s*(lw|sw)\s+[^,]+,\s*(\d+)\(sp\)\s*", line)
        if match is None:
            continue
        offset = int(match.group(2))
        if offset >= SPILL_BYTES or offset % 4:
            continue
        key = "loads" if match.group(1) == "lw" else "stores"
        counts[key] += 1
        counts["offsets"].add(offset)
    return {
        "staticLoads": counts["loads"],
        "staticStores": counts["stores"],
        "staticSlotsTouched": len(counts["offsets"]),
    }


# Run command with cwd and timeout; reject nonzero exit and return stdout, optionally
# concatenating stderr.
def run(command, cwd=None, timeout=60, include_stderr=False):
    p = subprocess.run([str(x) for x in command], cwd=cwd, capture_output=True,
                       text=True, timeout=timeout)
    if p.returncode:
        raise RuntimeError(f"Command failed ({p.returncode}): {command}\n{p.stdout}\n{p.stderr}")
    return p.stdout + (p.stderr if include_stderr else "")


# Yield named TIR programs and instruction limits from stored examples and generated boundary
# workloads.
def cases():
    for name in ["diamond", "sum", "infinite-loop", "select3"]:
        yield name, (ROOT / "examples" / f"{name}.tir").read_text(), 1000
    for name, limit in [
        ("reaction-direction", 1000),
        ("tritwise", 1000),
        ("tree-lookup", 10_000),
    ]:
        yield name, (ROOT / "examples" / f"{name}.tir").read_text(), limit
    diamond = (ROOT / "examples/diamond.tir").read_text()
    for a in [5, 9]:
        yield f"diamond-{a}", diamond.replace("const 2", f"const {a}"), 1000
    for width in [1, 2, 6, 12]:
        bound = (3 ** width - 1) // 2
        for a, b in [(-bound, -1), (-bound, 1), (bound, 1), (bound, -1), (0, 0), (-bound, bound)]:
            for op in ["tadd.checked", "tsub.checked", "tcmp3"]:
                rt = "trit" if op == "tcmp3" else f"ti<{width}>"
                source = f"""func @f() -> {rt} {{entry:
%a: ti<{width}> = const {a}
%b: ti<{width}> = const {b}
%r: {rt} = {op} %a, %b
ret %r
}}"""
                yield f"w{width}-{a}-{b}-{op}", source, 50
    for n in [-4, -1, 0, 1, 4]:
        yield f"neg-{n}", f"func @f() -> ti<2> {{entry: %a: ti<2> = const {n} %r: ti<2> = tneg.checked %a ret %r}}", 10
        yield f"convert-{n}", f"func @f() -> trit {{entry: %a: ti<2> = const {n} %r: trit = tconvert.checked %a ret %r}}", 10
    for c in [-1, 0, 1]:
        yield f"select-{c}", f"""func @f() -> ti<2> {{entry:
%c: trit = const {c} %a: ti<2> = const -4 %b: ti<2> = const 0 %d: ti<2> = const 4
%r: ti<2> = tselect3 %c, %a, %b, %d ret %r}}""", 10
    # Swap live loop parameters: a sequential copy would incorrectly return zero.
    yield "parallel-copy", """func @swap() -> ti<2> {
entry: %one: ti<2> = const 1 %two: ti<2> = const 2 %zero: ti<2> = const 0
br loop(%one, %two, %zero)
loop(%a: ti<2>, %b: ti<2>, %n: ti<2>):
%c: trit = tcmp3 %n, %one
switch3 %c, body, done, done
body: %next: ti<2> = tadd.checked %n, %one br loop(%b, %a, %next)
done: %result: ti<2> = tsub.checked %a, %b ret %result
}""", 100
    simple = "func @f() -> trit {entry: %a: trit = const 1 ret %a}"
    for limit in [1, 2, 3]:
        yield f"budget-{limit}", simple, limit
    for limit in [2, 3, 10]:
        yield f"overflow-budget-{limit}", "func @f() -> ti<1> {entry: %a: ti<1> = const 1 %b: ti<1> = tadd.checked %a, %a ret %b}", limit


# Require the pinned unmodified R2R checkout, build the simulator and backend experiment,
# compare interpreter results to both simulated targets, and write provenance and measurements.
def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--r2r-root", type=Path, default=ROOT / ".external/RV32IToREBEL")
    parser.add_argument("--output", type=Path, default=ROOT / "TestResults/backend")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--cxx", default="clang++")
    args = parser.parse_args()
    upstream, output = args.r2r_root.resolve(), args.output.resolve()
    revision = run(["git", "-C", upstream, "rev-parse", "HEAD"]).strip()
    if revision != PIN or run(["git", "-C", upstream, "status", "--porcelain", "--untracked-files=no"]).strip():
        raise RuntimeError(f"Requires an unmodified R2R checkout at {PIN}")
    output.mkdir(parents=True, exist_ok=True)
    code = upstream / "code"
    binary = output / "R2R"
    # Old source relies on transitive standard-library includes. Supply these
    # at compile time; do not patch upstream arithmetic or simulator behavior.
    sources = [upstream / p for p in run(["git", "-C", upstream, "ls-files", "code"]).splitlines() if p.endswith(".cpp")]
    build = [args.cxx, "-std=c++20", "-O2", "-include", "algorithm", "-include", "limits", "-include", "cmath",
             "-I", code, *sources, "-o", binary]
    run(build, timeout=120)
    dll = ROOT / "tools/BackendExperiment/bin/Release/net10.0/BackendExperiment.dll"
    run([args.dotnet, "build", ROOT / "tools/BackendExperiment/BackendExperiment.csproj",
         "-c", "Release", "--no-restore", "-m:1", "-p:UseSharedCompilation=false"])
    results = []
    for name, source, limit in cases():
        directory = output / name
        directory.mkdir(exist_ok=True)
        tir, assembly = directory / "input.tir", directory / "input.s"
        tir.write_text(source)
        expected = json.loads(run([args.dotnet, dll, tir, assembly, limit]))
        transcript = run([binary, assembly], cwd=directory, timeout=10, include_stderr=True)
        (directory / "simulator.txt").write_text(transcript)
        if re.search(r"failed|undefined|unsupported|illegal|unable|error", transcript, re.I):
            raise AssertionError(f"{name}: simulator diagnostic; inspect {directory}")
        measurements = {}
        for target in ["RV32I", "REBEL-6"]:
            segment = transcript.split(target + " SIMULATION\n", 1)[1]
            if target == "RV32I":
                segment = segment.split("REBEL-6 SIMULATION\n", 1)[0]
            # Read the signed decimal value of ABI register abi from the current target's
            # register dump; reject a missing register.
            def register(abi):
                match = re.search(rf"^x\d+\s+{abi}\s+0x[0-9a-fA-F]+\s+(-?\d+)\s*$", segment, re.M)
                if not match:
                    raise AssertionError(f"{name}: missing {target} {abi}")
                return int(match[1])
            actual = (register("gp"), register("a1"))
            if actual != (expected["status"], int(expected["value"])):
                raise AssertionError(f"{name}: {target} {actual} != {expected}")
            match = re.search(rf"{target}: Instructions ran count = (\d+); (?:bit|trit)flip count when writing to registers = (\d+)", transcript)
            if not match:
                raise AssertionError(f"{name}: missing {target} counters")
            measurements[target] = {"instructions": int(match[1]), "registerFlips": int(match[2])}
        assembly_text = assembly.read_text()
        results.append({"name": name, "sourceSha256": hashlib.sha256(source.encode()).hexdigest(),
                        "expected": expected, "targets": measurements,
                        "assemblyText": {
                            "utf8Bytes": len(assembly_text.encode("utf-8")),
                            "lines": len(assembly_text.splitlines())
                        },
                        "spillTraffic": count_static_spill_accesses(assembly_text)})
    working_tree_changes = run(["git", "-C", ROOT, "status", "--porcelain"]).strip()
    backend_sources = ["R2RBackend.cs", "Rv32Emitter.cs", "ScalarRegisterAllocator.cs",
                       "TernaryScalarLowering.cs", "Interpreter.cs"]
    report = {"triadRevision": run(["git", "-C", ROOT, "rev-parse", "HEAD"]).strip(),
              "triadWorkingTreeClean": not working_tree_changes,
              "r2rRevision": revision,
              "r2rBinarySha256": hashlib.sha256(binary.read_bytes()).hexdigest(),
              "host": platform.platform(),
              "dotnetSdk": run([args.dotnet, "--version"]).strip(),
              "compiler": run([args.cxx, "--version"]).splitlines()[0],
              "buildFlags": ["-std=c++20", "-O2", "-include algorithm", "-include limits", "-include cmath"],
              "backendSha256": {
                  name: hashlib.sha256((ROOT / "src/TIR.Core" / name).read_bytes()).hexdigest()
                  for name in backend_sources
              },
              "measurementDefinitions": {
                  "instructions": "Dynamic target instructions reported by the pinned R2R simulator.",
                  "registerFlips": "Simulator register-write flip proxy; not physical switching or energy.",
                  "assemblyText": "UTF-8 bytes and lines of emitted RV32I assembly, not encoded machine-code size.",
                  "spillTraffic": "Static lw/sw instructions using aligned offsets in the 2,032-byte scalar spill region; dynamic spill traffic is unavailable.",
                  "timing": "Not measured."
              },
              "cases": results}
    (output / "report.json").write_text(json.dumps(report, indent=2) + "\n")
    print(f"PASS: {len(results)} programs matched TIR on both RV32I and REBEL-6; {output / 'report.json'}")


if __name__ == "__main__":
    main()
