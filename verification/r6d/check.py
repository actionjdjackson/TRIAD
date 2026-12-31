"""Compare the emitted instructions with the exact-rational TIR interpreter."""
import hashlib
import json
import random
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(ROOT / "verification/r6c2d"))
from check_ram import execute, extract, reg, MODES

if hasattr(sys, "set_int_max_str_digits"):
    sys.set_int_max_str_digits(10000)
build = Path(sys.argv[1]).resolve()
out = build / "float27"
out.mkdir()
cases = {}
F = "tf<18,9>"
H, L = 193710244, 64570082

def add(name, source, steps=1000, ext="tir"):
    assert name not in cases
    cases[name] = (steps, ext)
    folder = out / name
    folder.mkdir()
    (folder/("input."+ext)).write_text(source)

def num(n, d=1):
    return f"{n}, {d}, evenrank"

def literal(m, e):
    return num(m * 3**max(0,e-17), 3**max(0,17-e))

def binary(name, op, a, b, rounding="evenrank"):
    dest = "bool" if op.startswith("fcmp") else F
    suffix = "" if dest=="bool" else ", "+rounding
    add(name, f"""func @test() -> {dest} {{
entry:
    %a: {F} = fconst {a}
    %b: {F} = fconst {b}
    %r: {dest} = {op} %a, %b{suffix}
    ret %r
}}""")

thirds = (ROOT/"examples/float-thirds.tir").read_text()
add("thirds", thirds)
add("limit", thirds, 3)
add("source", "var a: float = 1.5; var b: float = 2.5; return a * b + a;", ext="triad")
add("loop", "var x: float = -2.5; var s: float = 0.0; for i in 1...3 { s += x; } return s;", ext="triad")
add("branch", f"""func @test() -> {F} {{
entry:
    %a: {F} = fconst {num(1)}
    %b: {F} = fconst {num(-1,9)}
    %c: bool = fcmp.lt %b, %a
    %t: trit = tconvert.checked %c
    switch3 %t, exit(%a), exit(%a), exit(%b)
exit(%v: {F}):
    ret %v
}}""")
add("overflow", "func @test() -> ti<2> {entry: %a: ti<2> = const 4 %r: ti<2> = tadd.checked %a, %a ret %r }")
add("convert", f"func @test() -> {F} {{ entry: %a: ti<12> = const -265720 %b: {F} = itof %a, evenrank ret %b }}")
add("rotate", f"""func @test() -> {F} {{
entry:
    %n: ti<12> = const 3
    %one: ti<12> = const 1
    %x: {F} = fconst {num(2)}
    %y: {F} = fconst {num(-1,3)}
    br loop(%n, %x, %y)
loop(%i: ti<12>, %a: {F}, %b: {F}):
    %cmp: trit = tcmp3 %i, %one
    switch3 %cmp, exit(%a), exit(%a), body
body:
    %next: ti<12> = tsub.checked %i, %one
    br loop(%next, %b, %a)
exit(%r: {F}):
    ret %r
}}""")
tiny = literal(1,-9841)
top = literal(H,9840)
vals = [num(0),num(1),num(-2),"nan","pinf","ninf"]
for op in ("fadd","fsub","fmul","fdiv"):
    for i,a in enumerate(vals):
        for j,b in enumerate(vals):
            binary(f"{op}-{i}-{j}",op,a,b)
for pred in ("eq","ne","lt","le","gt","ge","ord","uno"):
    for i,(a,b) in enumerate([(num(-2),num(-1)),(num(1),num(1)),("pinf",num(0)),("nan",num(2))]):
        binary(f"cmp-{pred}-{i}","fcmp."+pred,a,b)
for kind in ("nan","inf","finite","zero","subnormal","normal"):
    for i,v in enumerate([tiny,num(0),num(-1),"nan","pinf"]):
        add(f"class-{kind}-{i}",f"func @test() -> bool {{entry: %x: {F} = fconst {v} %r: bool = fis.{kind} %x ret %r }}")
for policy in ("evenrank","towardzero"):
    for name,op,a,b in [
        ("top","fadd",top,literal(1,9840)),("over","fmul",top,num(3)),
        ("gap","fadd",num(H),num(1)),("oddgap","fadd",num(3*H),num(3)),
        ("half","fdiv",literal(3,-9841),num(2)),("halfzero","fdiv",tiny,num(2)),
        ("tie","fdiv",num(129140167),num(2)),("neg","fdiv",num(-129140167),num(2)),
        ("under","fmul",tiny,num(1,3)),("near","fmul",tiny,num(2,3)),
        ("sub","fsub",literal(L,-9840),literal(H,-9841)),
        ("extreme","fdiv",top,tiny),("vanish","fdiv",tiny,top),
        ("cancel","fsub",num(3*L),num(H)),("below","fadd",top,tiny),
        ("submul","fmul",literal(H,-9841),num(1,9))]:
        binary(name+"-"+policy,op,a,b,policy)
rng=random.Random(60327)
for i in range(80):
    def val():
        return literal(rng.choice([-1,1])*rng.randint(L,H),rng.randint(-24,24))
    binary(f"seed{i}",("fadd","fsub","fmul","fdiv")[i%4],val(),val(),("evenrank","towardzero")[i//4%2])

manifest=out/"cases.txt"
manifest.write_text("".join(f"{k} {n} {ext}\n" for k,(n,ext) in cases.items()))
subprocess.run(["dotnet",HERE/"bin/Release/net10.0/Oracle.dll",manifest],check=True)
cli=ROOT/"src/TRIAD.Cli/bin/Release/net10.0/triad.dll"
for name in ("thirds","source"):
    folder=out/name
    ext=cases[name][1]
    cmd=["dotnet",cli,"emit-native",folder/("input."+ext),"1000","--float27"]
    if ext=="tir":
        cmd.append("--tir")
    if subprocess.check_output(cmd)!=(folder/"native.tas").read_bytes():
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
        profile=extract(p.stdout,mode)
        profile["exponent"]=reg(p.stdout,13,"a3")
        got=[profile["value"],profile["exponent"],profile["status"]]
        if got!=expected:
            print("FAIL",name,expected,got,flush=True)
            return None
        samples.append(profile)
    if samples.count(samples[0])!=3:
        raise ValueError("Memory modes differ "+name)
    return dict(samples[0],sha256=hashlib.sha256(asm.read_bytes()).hexdigest())

with ThreadPoolExecutor(max_workers=3) as pool:
    report=dict(zip(cases,pool.map(run,cases)))
if None in report.values():
    raise SystemExit("Float27 mismatch")
(out/"report.json").write_text(json.dumps(report,indent=2)+"\n")
if len(sys.argv)>2 and json.loads(Path(sys.argv[2]).read_text())!=report:
    raise SystemExit("Float27 reference reports differ")
print(f"PASS {len(report)} Float27 cases in all three modes")
