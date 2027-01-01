"""R6E comparison with the independent exact-rational complex interpreter."""
import hashlib
import json
import random
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[1]
sys.path.insert(0,str(ROOT/"verification/r6c2d"))
from check_ram import execute,extract,reg,MODES

if hasattr(sys,"set_int_max_str_digits"):
    sys.set_int_max_str_digits(10000)
build=Path(sys.argv[1]).resolve()
out=build/"complex"
out.mkdir()
cases={}
F="tf<18,9>"

def add(name,text,budget=1000,ext="tir"):
    folder=out/name
    folder.mkdir()
    (folder/("input."+ext)).write_text(text)
    cases[name]=(budget,ext)

def literal(n):
    if isinstance(n,str):
        return n
    if isinstance(n,tuple):
        m,e=n
        return f"{m*3**max(0,e-17)}, {3**max(0,17-e)}, evenrank"
    return f"{n}, 1, evenrank"

def example(name,op,v,mode="evenrank",budget=1000):
    body="entry:\n"
    for s,x in zip("abcd",v):
        body+=f"%{s}: {F} = fconst {literal(x)}\n"
    body+="%x: complex = cx.make %a, %b\n%y: complex = cx.make %c, %d\n"
    args="%x" if op in ("conj","neg","abs2") else "%x, %y"
    if op in ("abs2","mul","div","add","sub"):
        args+=", "+mode
    typ="bool" if op in ("eq","ne") else F if op=="abs2" else "complex"
    body+=f"%r: {typ} = cx.{op} {args}\n"
    if typ=="complex":
        for part in ("real","imag"):
            add(name+part,f"func @f() -> {F} {{ {body}%p: {F} = cx.{part} %r ret %p }}",budget)
    else:
        add(name,f"func @f() -> {typ} {{ {body}ret %r }}",budget)

for op in ("add","sub","mul","div","eq","ne","abs2","conj","neg"):
    example(op,op,[3,4,1,-2])
example("budget","mul",[3,4,1,-2],budget=7)
H,L=193710244,64570082
top=(H,9840)
tiny=(1,-9841)
for name,values in {
    "maximum":[top]*4, "min":[tiny]*4, "unit":[0,1,0,1],
    "zero":[3,-4,0,0], "inf":[3,-4,"pinf",2],
    "both":[3,"ninf",0,"pinf"],"nan":[1,2,"pinf","nan"],
    "huge":[top,tiny,tiny,top],"cancel":[H,H-1,H-2,H-1],
    "finite":[ "pinf",top,1,top],"opposite":["pinf","pinf",1,1],
    "term":["ninf",1,0,1], "under":[tiny,tiny,2,0],
    "half":[129140167,129140165,2,0]}.items():
    for op in ("mul","div"):
        example(name+op,op,values)
example("halfzero","div",[129140167,129140165,2,0],"towardzero")
example("absinf","abs2",["pinf","nan",0,0])
example("same","eq",[1,2,1,2])
example("selfnan","ne",["nan",0,"nan",0])
rng=random.Random(61027)
for i in range(12):
    values=[(rng.choice([-1,1])*rng.randint(L,H),rng.randint(-35,35)) for _ in range(4)]
    for op in ("mul","div"):
        example(f"seed{i}{op}",op,values,("evenrank","towardzero")[i%2])
add("source","var z: complex = 3 + 4i; var w: complex = 1 - 2i; var t: complex = z * w; return t.real;",ext="triad")
add("loop","var z: complex = 1 + 0i; for i in 1...3 { z = z * complex(0,1); } return z.imag;",ext="triad")

add("orbit",(HERE/"orbit.triad").read_text(),10000,"triad")
manifest=out/"cases.txt"
manifest.write_text("".join(f"{k} {n} {ext}\n" for k,(n,ext) in cases.items()))
subprocess.run(["dotnet",HERE.parent/"r6d/bin/Release/net10.0/Oracle.dll",manifest],check=True)
for name in ("source","loop","orbit"):
    folder=out/name
    cli=ROOT/"src/TRIAD.Cli/bin/Release/net10.0/triad.dll"
    if subprocess.check_output(["dotnet",cli,"emit-native",folder/"input.triad",str(cases[name][0]),"--float27"])!=(folder/"native.tas").read_bytes():
        raise ValueError("CLI mismatch "+name)

def run(name):
    folder=out/name
    expected=json.loads((folder/"oracle.json").read_text())
    asm=folder/"native.tas"
    samples=[]
    for mode in MODES:
        p=execute(build/"direct",asm,mode,folder)
        if p.returncode:
            raise ValueError((name,p.stdout[-500:]))
        row=extract(p.stdout,mode)
        row["exponent"]=reg(p.stdout,13,"a3")
        got=[row["value"],row["exponent"],row["status"]]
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
    raise SystemExit("Complex mismatch")
(out/"report.json").write_text(json.dumps(report,indent=2)+"\n")
if len(sys.argv)>2 and json.loads(Path(sys.argv[2]).read_text())!=report:
    raise SystemExit("Complex reference reports differ")
print(f"PASS {len(report)} complex cases in all three modes")
