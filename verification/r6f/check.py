"""Exercise both Float27 pairs and multiword arrays in the R6C2D driver."""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import subprocess
import sys

HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[1]
sys.path.insert(0,str(ROOT/"verification/r6c2d"))
from check_ram import execute,extract,reg,MODES

build=Path(sys.argv[1]).resolve()
out=build/"wide"
out.mkdir()
cases={}

def add(name,source,budget=10000,profile="arrays",trap=None):
    folder=out/name
    folder.mkdir()
    (folder/"input.triad").write_text(source)
    cases[name]=(budget,profile,trap)

prefix="let z: complex = complex(3,4); let w: complex = complex(1,-2); "
for op,name in zip("+-*/",["add","sub","mul","div"]):
    add(name,prefix+"return z "+op+" w;",profile="pair")
add("nan",prefix+"return z / complex(0,0);",profile="pair")
add("budget",prefix+"return z * w;",2,"pair")
add("orbit","var z: complex = complex(0,1); for i in 1...3 { z = z * complex(0,1); } return z;",profile="pair")
add("product",(HERE/"product.triad").read_text())
for t,x,y,zero,n in [("float","1.5","-2.25","0.0",3192),
                     ("complex","complex(1,2)","complex(-3,4)","complex(0,0)",1596)]:
    p=f"var a: {t}[1] = [{x}]; "
    fixed=f"var a: {t}[3=] = [{x}]; "
    def test(tag,body,trap=None):
        add(t+tag,body,trap=trap)
    test("default",fixed+"return a[2];")
    test("write",fixed+f"a[2]={y}; return a[2];")
    test("fixedpush",fixed+f"a.push({y}); return a[1];")
    test("fixedpop",fixed+"return a.pop;")
    test("cap",f"var a: {t}[1!] = [{x}]; a.push({y}); return a[0];")
    test("grow",p+f"var b: [{t}] = a; a.push({y}); return b[1];")
    test("reserve",p+f"a.reserve(20); a.push({y}); return a.pop;")
    test("copy",p+f"var b: [{t}] := a; b[0]={y}; return a[0];")
    test("self",p+"a.push(a); return a[1];")
    test("bulk",p+f"a.push([{y},{x}]); var b: [{t}] = a.pop(2); return b[0];")
    test("slice",p+f"a.push({y}); var b: [{t}] = a.slice(1,1); return b[0];")
    test("concat",p+f"var b: [{t}] = a+a; return b[1];")
    test("snapshot",f"var a: [{t}] = [{x},{y}]; var s: {t} = {zero}; for v in a {{ a[1]={x}; s+=v; }} return s;")
    test("empty",f"var a: [{t}] = []; return a.pop;")
    test("negative",p+"return a[-1];")
    test("past",p+"return a[1];")
    test("maximum",f"var a: {t}[{n}=] = []; a[{n-1}]={y}; return a[{n-1}];")
    test("exhaust",f"var a: {t}[{n+1}] = []; return a.count;",9)
    test("stage",p+f"a.reserve({n}); return a[0];",9)
    test("reuse",f"var s: {t} = {zero}; for i in 1...80 {{ var a: {t}[100] = [{x}]; s+=a[0]; }} return s;")
    test("runtime",f"let n: ti<12> = 3; var a: {t}[n] = [{x}]; a.push({y}); return a.capacity;")
add("mixed","""var f: float[1] = [1.5];
var z: complex[1] = [complex(3,4)];
var i: ti<12>[1] = [0];
f.push(-4.5); z.push(complex(1,-2)); i.push(1);
var p: complex = z[i[0]] * z[i[1]];
f.reserve(8); z.reserve(5);
return p + complex(f[i[0]],f[i[1]]);""")
add("mixedlimit","var f: float[2] = [1.0]; var a: complex[1596] = []; return f[0];",trap=9)
add("mixedfit","var f: float[2] = [1.0]; var a: complex[1595] = []; return f[0];")

manifest=out/"cases.txt"
manifest.write_text("".join(f"{k} {n} triad {profile}\n" for k,(n,profile,_) in cases.items()))
subprocess.run(["dotnet",HERE.parent/"r6d/bin/Release/net10.0/Oracle.dll",manifest],check=True)
cli=ROOT/"src/TRIAD.Cli/bin/Release/net10.0/triad.dll"
for name in ("product","mul","mixed"):
    path=out/name
    n,profile,_=cases[name]
    cmd=["dotnet",cli,"emit-native",path/"input.triad",str(n),"--float27"]
    if profile=="arrays":
        cmd.append("--dynamic-arrays")
    if subprocess.check_output(cmd)!=(path/"native.tas").read_bytes():
        raise ValueError("CLI mismatch "+name)

def run(name):
    folder=out/name
    expected=json.loads((folder/"oracle.json").read_text())
    trap=cases[name][2]
    if trap:
        # Reference cells are elements. Native capacity counts physical words.
        if expected[2]!=0:
            raise ValueError((name,expected))
        expected=[0,0,trap,0,0]
    asm=folder/"native.tas"
    samples=[]
    for mode in MODES:
        p=execute(build/"direct",asm,mode,folder)
        if p.returncode:
            raise ValueError((name,p.stdout[-500:]))
        row=extract(p.stdout,mode)
        row.update(exponent=reg(p.stdout,13,"a3"),imag=reg(p.stdout,14,"a4"),
                   imagExponent=reg(p.stdout,15,"a5"))
        got=[row[k] for k in ("value","exponent","status","imag","imagExponent")]
        if got!=expected:
            print("FAIL",name,expected,got,flush=True)
            return None
        samples.append(row)
    if samples.count(samples[0])!=3:
        raise ValueError("Memory modes differ "+name)
    return dict(samples[0],sha256=hashlib.sha256(asm.read_bytes()).hexdigest())

with ThreadPoolExecutor(max_workers=3) as pool:
    report=dict(zip(cases,pool.map(run,cases)))
if None in report.values():
    raise SystemExit("R6F mismatch")
(out/"report.json").write_text(json.dumps(report,indent=2)+"\n")
if len(sys.argv)>2 and json.loads(Path(sys.argv[2]).read_text())!=report:
    raise SystemExit("R6F reference reports differ")
print(f"PASS {len(report)} R6F cases in all three modes")
