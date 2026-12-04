#!/usr/bin/env python3
"""Build and execute TRIAD source examples natively on macOS ARM64."""
import argparse
import hashlib
import json
from pathlib import Path
import platform
import subprocess
from run_experiment import ROOT


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet",default="dotnet")
    parser.add_argument("--output",type=Path,default=ROOT/"TestResults/macos-arm64")
    args=parser.parse_args()
    if platform.system()!="Darwin":
        raise RuntimeError("This verification requires native ARM64 macOS execution.")
    cli=ROOT/"src/TRIAD.Cli/bin/Release/net10.0/triad.dll"
    def run(command,code=0):
        p=subprocess.run([str(x) for x in command],text=True,capture_output=True,timeout=60)
        if p.returncode!=code:raise AssertionError(f"{command}: exit {p.returncode}, expected {code}\n{p.stdout}\n{p.stderr}")
        return p
    output=args.output.resolve();output.mkdir(parents=True,exist_ok=True)
    cases=[]
    for name in ["sum","diamond","polarity","lazy-selection","boolean","algebra","updates","reaction-direction","scalar-arithmetic","target-macos-arm64"]:
        source=ROOT/f"examples/triad/{name}.triad"
        binary=output/name
        expected=run([args.dotnet,cli,"run",source]).stdout
        run([args.dotnet,cli,"build",source,"--target","MacOS_ARM64","-o",binary])
        actual=run([binary]).stdout
        if actual!=expected:raise AssertionError(f"{name}: {actual!r} != {expected!r}")
        architecture=run(["/usr/bin/file","-b",binary]).stdout.strip()
        if "Mach-O 64-bit executable arm64" not in architecture:raise AssertionError(architecture)
        cases.append({"name":name,"sourceSha256":hashlib.sha256(source.read_bytes()).hexdigest(),"result":actual.strip(),"nativeExecuted":True,"architecture":architecture})
    traps=[("overflow","func main() -> ti<12> { return 265720 * 265720; }",100,1),
           ("divide-zero","func main() -> ti<12> { return 1 / 0; }",100,7),
           ("negative-tolerance","func main() -> trit { return BandedComparison(1, 0, -1); }",100,3),
           ("budget","func main() -> trit { return 1; }",1,2),
           ("loop-budget","func main() -> ti<12> { var i: ti<12> = 0; while i == 0 { i += 0; } return i; }",20,2)]
    for name,text,budget,status in traps:
        source=output/(name+".triad");source.write_text(text);binary=output/name
        run([args.dotnet,cli,"run",source,budget],1)
        run([args.dotnet,cli,"build",source,budget,"--target","MacOS_ARM64","-o",binary])
        result=run([binary],status)
        if result.stdout or f"status {status}" not in result.stderr:raise AssertionError(name)
        cases.append({"name":name,"nativeExecuted":True,"status":status,"diagnostic":result.stderr.strip()})
    # Native TIR memory: tree lookup and deterministic memory traps.
    source=ROOT/"examples/tree-lookup.tir";binary=output/"tree-lookup"
    expected=run([args.dotnet,cli,"run",source,"--tir"]).stdout
    run([args.dotnet,cli,"build",source,"--tir","--target","MacOS_ARM64","-o",binary])
    if run([binary]).stdout!=expected:raise AssertionError("Native tree lookup mismatch")
    cases.append({"name":"tree-lookup","nativeExecuted":True,"result":expected.strip()})
    for name,text,flags,status in [
        ("negative-allocation","func @f() -> ti<12> {entry: %n: ti<12> = const -1 %b: buf<trit> = mem.alloc %n ret %n}",[],8),
        ("empty-index","func @f() -> trit {entry: %n: ti<12> = const 0 %b: buf<trit> = mem.alloc %n %r: trit = mem.load %b, %n ret %r}",[],10),
        ("cell-budget","func @f() -> ti<12> {entry: %n: ti<12> = const 1 %b: buf<trit> = mem.alloc %n ret %n}",["--max-cells","0"],9),
        ("allocation-budget","func @f() -> ti<12> {entry: %n: ti<12> = const 0 %b: buf<trit> = mem.alloc %n ret %n}",["--max-allocations","0"],9)]:
        source=output/(name+".tir");source.write_text(text);binary=output/name
        run([args.dotnet,cli,"run",source,"--tir",*flags],1)
        run([args.dotnet,cli,"build",source,"--tir",*flags,"--target","MacOS_ARM64","-o",binary])
        result=run([binary],status)
        if result.stdout or f"status {status}" not in result.stderr:raise AssertionError(name)
        cases.append({"name":name,"nativeExecuted":True,"status":status,"diagnostic":result.stderr.strip()})
    # Selection conflicts and invalid CLI requests must not replace an existing output.
    protected=output/"protected";protected.write_text("keep this output")
    source=ROOT/"examples/triad/target-macos-arm64.triad"
    for command in [["build",source,"--target","RV32I","-o",protected],
                    ["build",source], ["emit-c",source,"--target","REBEL6"],
                    ["build",source,"-o",source]]:
        run([args.dotnet,cli,*command],2)
    if protected.read_text()!="keep this output":raise AssertionError("Failed build replaced output")
    # LLVM output can itself be linked and executed without the .NET runtime.
    llvm=output/"reaction-direction.ll"
    llvm.write_text(run([args.dotnet,cli,"emit-llvm",source]).stdout)
    executable=output/"reaction-from-llvm"
    run(["/usr/bin/xcrun","clang","-target","arm64-apple-macos11",llvm,"-o",executable])
    if run([executable]).stdout.strip()!="1 : trit":raise AssertionError("LLVM round trip failed")
    report={"host":platform.platform(),"nativeArchitecture":"arm64","clang":run(["/usr/bin/xcrun","clang","--version"]).stdout.splitlines()[0],
            "backendSha256":hashlib.sha256((ROOT/"src/TIR.Core/MacOSArm64Backend.cs").read_bytes()).hexdigest(),
            "llvmRoundTripExecuted":True,"cliFailureChecks":4,"cases":cases}
    (output/"report.json").write_text(json.dumps(report,indent=2)+"\n")
    print(f"PASS: {len(cases)} native ARM64 programs, LLVM round trip, and 4 CLI failure checks.")


if __name__=="__main__":main()
