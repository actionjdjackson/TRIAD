#!/usr/bin/env python3
"""Offline cross-checks of ternary software lowerings on pinned backend tools."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
from run_experiment import ROOT, PIN as R2R_PIN, run
from check_native import PIN as WORKBENCH_PIN


def cases():
    def program(op, values, width=12, result=None):
        result = result or f"ti<{width}>"
        declarations = " ".join(f"%{name}: {ty or f'ti<{width}>'} = const {value}" for name, value, ty in values)
        return f"func @f() -> {result} {{entry: {declarations} %r: {result} = {op} ret %r}}"
    for op in ["tmul.checked","tdiv.checked","trem"]:
        for a,b in [(7,3),(-7,3),(7,-3),(-7,-3),(0,0),(1,0),(-265720,-1),(265720,1),(265720,265720),(132860,2),(132861,2),(515,515),(516,516)]:
            yield f"{op}-{a}-{b}",program(f"{op} %a, %b",[("a",a,None),("b",b,None)]),20
        for budget in [2,3,4]:
            yield f"{op}-budget-{budget}",program(f"{op} %a, %b",[("a",265720,None),("b",265720 if op=="tmul.checked" else 0,None)]),budget
    for a,b,e in [(103,100,2),(102,100,2),(98,100,2),(97,100,2),(265720,-265720,265720),(-265720,265720,265720),(1,0,-1),(0,0,0)]:
        yield f"band-{a}-{b}-{e}",program("tcmp.band %a, %b, %e",[("a",a,None),("b",b,None),("e",e,None)],result="trit"),20
    for v,lo,hi in [(-4,-2,2),(-2,-2,2),(2,-2,2),(4,-2,2),(0,2,-2)]:
        yield f"range-{v}-{lo}-{hi}",program("tcmp.range %v, %lo, %hi",[("v",v,None),("lo",lo,None),("hi",hi,None)],result="trit"),20
    for op in ["trit.min","trit.max","trit.xor","trit.cons","trit.sum","trit.mul","trit.imp"]:
        for a,b,width in [(-4,2,2),(4,-2,2),(-265720,265720,12)]:
            yield f"{op}-{a}-{b}",program(f"{op} %a, %b",[("a",a,None),("b",b,None)],width),20
    for op in ["tshl.checked","tshr","trol","tror"]:
        for v,n in [(-4,1),(4,1),(0,265720),(-265720,11),(265720,12),(1,-1),(1,265720)]:
            yield f"{op}-{v}-{n}",program(f"{op} %v, %n",[("v",v,None),("n",n,None)]),20
    for v,n in [(-265720,0),(265720,11),(-4,1),(4,12),(4,-1)]:
        yield f"extract-{v}-{n}",program("trit.extract %v, %n",[("v",v,None),("n",n,None)],result="trit"),20
        yield f"insert-{v}-{n}",program("trit.insert %v, %n, %d",[("v",v,None),("n",n,None),("d",-1,"trit")]),20
    for op in ["tabs","trit.neg"]:
        yield op,program(f"{op} %a",[("a",-265720,None)]),20
    for op in ["tmin","tmax"]:
        yield op,program(f"{op} %a, %b",[("a",-265720,None),("b",265720,None)]),20
    for budget in [3,4,5]:
        yield f"band-budget-{budget}",program("tcmp.band %a, %b, %e",[("a",1,None),("b",0,None),("e",-1,None)],result="trit"),budget


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet",default="dotnet")
    parser.add_argument("--output",type=Path,default=ROOT/"TestResults/ternary-backends")
    args=parser.parse_args()
    wbroot=ROOT/".external/ternary-workbench"
    for directory,pin in [(wbroot,WORKBENCH_PIN),(ROOT/".external/RV32IToREBEL",R2R_PIN)]:
        if run(["git","-C",directory,"rev-parse","HEAD"]).strip()!=pin or run(["git","-C",directory,"status","--porcelain","--untracked-files=no"]).strip():
            raise RuntimeError(f"Expected pinned unmodified tool: {directory}")
    wb=wbroot/"TernaryWorkbench/src/TernaryWorkbench.Cli/bin/Release/net10.0/TernaryWorkbench.Cli.dll"
    experiment=ROOT/"tools/BackendExperiment/bin/Release/net10.0/BackendExperiment.dll"
    binary=ROOT/"TestResults/backend/R2R"
    def workbench(command,source):
        p=subprocess.run([args.dotnet,str(wb),"rebel6",command,"-"],input=source,text=True,capture_output=True,timeout=20)
        if p.returncode or p.stderr.strip():raise RuntimeError(p.stdout+p.stderr)
        return p.stdout
    output=args.output.resolve();output.mkdir(parents=True,exist_ok=True)
    results=[]
    for name,source,budget in cases():
        directory=output/name;directory.mkdir(exist_ok=True)
        tir=directory/"input.tir";tir.write_text(source)
        asm=directory/"baseline.s";native=directory/"native.tas"
        expected=json.loads(run([args.dotnet,experiment,tir,asm,budget]))
        native_expected=json.loads(run([args.dotnet,experiment,"--native",tir,native,budget]))
        if native_expected!=expected:raise AssertionError(name)
        machine=workbench("asm",native.read_text())
        decoded=workbench("dis",machine)
        if workbench("asm",decoded).splitlines()!=machine.splitlines():raise AssertionError(f"{name}: encoding mismatch")
        (directory/"machine.trits").write_text(machine)
        transcript=run([binary,asm],cwd=directory,timeout=30,include_stderr=True)
        (directory/"simulator.txt").write_text(transcript)
        if re.search(r"failed|undefined|unsupported|illegal|unable|error",transcript,re.I):raise AssertionError(f"{name}: upstream diagnostic")
        for target in ["RV32I","REBEL-6"]:
            segment=transcript.split(target+" SIMULATION\n")[1].split("REBEL-6 SIMULATION\n")[0]
            def register(abi):
                match=re.search(rf"^x\d+\s+{abi}\s+0x[0-9a-fA-F]+\s+(-?\d+)\s*$",segment,re.M)
                if not match:raise AssertionError(f"{name}: missing {target} {abi}")
                return int(match[1])
            if (register("gp"),register("a1"))!=(expected["status"],int(expected["value"])):
                raise AssertionError(f"{name}: {target} mismatch with {expected}")
        results.append({"name":name,"sourceSha256":hashlib.sha256(source.encode()).hexdigest(),"expected":expected,
                        "rv32iMatched":True,"r2rRebel6Matched":True,"nativeAssembled":True,"nativeEncodingRoundTrip":True,"nativeExecuted":False})
        if len(results)%20==0:print(f"Checked {len(results)} cases",flush=True)
    report={"r2rRevision":R2R_PIN,"workbenchRevision":WORKBENCH_PIN,
            "r2rBinarySha256":hashlib.sha256(binary.read_bytes()).hexdigest(),
            "backendSha256":{name:hashlib.sha256((ROOT/"src/TIR.Core"/name).read_bytes()).hexdigest() for name in ["R2RBackend.cs","NativeRebel6Backend.cs","TernaryScalarLowering.cs"]},"cases":results}
    (output/"report.json").write_text(json.dumps(report,indent=2)+"\n")
    print(f"PASS: {len(results)} programs matched both R2R simulators and assembled natively; native execution untested.")


if __name__=="__main__":main()
