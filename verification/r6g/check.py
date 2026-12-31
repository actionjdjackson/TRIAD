"""Paired R6F/optimized guest counts, with independent TIR result validation."""
import hashlib
import json
import random
import shutil
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(ROOT / "verification/r6c2d"))
from check_ram import execute, extract, reg, MODES, COUNTS

if hasattr(sys, "set_int_max_str_digits"):
    sys.set_int_max_str_digits(10000)
build = Path(sys.argv[1]).resolve()
out = Path(sys.argv[2]).resolve() if len(sys.argv)>2 else build/"performance"
out.mkdir()
oracle = ROOT/"verification/r6d/bin/Release/net10.0/Oracle.dll"
cli = ROOT/"src/TRIAD.Cli/bin/Release/net10.0/triad.dll"
groups = ("float27", "complex", "wide")
tasks = []

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def emit(folder, optimized):
    subprocess.run(["dotnet", oracle, folder/"cases.txt"] +
                   (["--optimize-float27"] if optimized else []), check=True)

def run(folder, asm, paired):
    rows = []
    target = folder/("optimized" if paired else "reference")
    target.mkdir()
    for mode in MODES:
        p = execute(build/"direct", asm, mode, target)
        if p.returncode:
            raise ValueError((folder, mode, p.stdout[-1000:]))
        row = extract(p.stdout, mode)
        row.update(exponent=reg(p.stdout,13,"a3"),imag=reg(p.stdout,14,"a4"),
                   imagExponent=reg(p.stdout,15,"a5"))
        rows.append(row)
    if rows != rows[:1]*3:
        raise ValueError(("RAM mode disagreement", folder, rows))
    return dict(rows[0],sha256=digest(asm),assemblyBytes=asm.stat().st_size)

def result(row,pair):
    keys = ["value","exponent","status","imag","imagExponent"] if pair else ["value","exponent","status"]
    return [row[k] for k in keys]

# Copy only source, reference assembly, oracle and manifest; never edit archives.
for group in groups:
    original=build/group
    folder=out/group
    folder.mkdir()
    shutil.copy2(original/"cases.txt",folder/"cases.txt")
    report=json.loads((original/"report.json").read_text())
    for line in (folder/"cases.txt").read_text().splitlines():
        name,*args=line.split()
        d=folder/name
        d.mkdir()
        for file in ("input."+args[1],"native.tas","oracle.json"):
            shutil.copy2(original/name/file,d/file)
        baseline=report[name]
        if digest(d/"native.tas")!=baseline["sha256"]:
            raise ValueError(("archived assembly changed",group,name))
        # R6F explicitly accounts for physical-bank exhaustion vs interpreter cells.
        expected=result(baseline,len(args)>2)
        tasks.append((group,name,len(args)>2,expected,baseline))
    # Regenerate the unchanged reference profile and require byte-for-byte
    # equality with the previously verified R6F assembly.
    emit(folder,False)
    for name,baseline in report.items():
        if digest(folder/name/"native.tas")!=baseline["sha256"]:
            raise ValueError(("default profile changed",group,name))
        expected=json.loads((folder/name/"oracle.json").read_text())
        actual=result(baseline,len(expected)==5)
        if actual!=expected and not (
            group=="wide" and name in ("floatexhaust","floatstage","complexexhaust","complexstage","mixedlimit")
            and actual==[0,0,9,0,0] and expected[2]==0):
            raise ValueError(("archived result differs from TIR",group,name,actual,expected))
    emit(folder,True)

# Focused additional cases: normalized/subnormal same-exponent sums,
# product carries and the midpoint immediately below the minimum significand.
extra=out/"boundaries"
extra.mkdir()
manifest=[]
H,L,B=193710244,64570082,387420489
def literal(m,e):
    return f"{m*3**max(0,e-17)}, {3**max(0,17-e)}, evenrank"
def add(name,source,ext="tir",budget=10000):
    d=extra/name
    d.mkdir()
    (d/("input."+ext)).write_text(source)
    manifest.append(f"{name} {budget} {ext}")
def binary(name,op,m,e,n,f,tie):
    typ="tf<18,9>"
    add(name,f"""func @test() -> {typ} {{
entry:
    %a: {typ} = fconst {literal(m,e)}
    %b: {typ} = fconst {literal(n,f)}
    %r: {typ} = {op} %a, %b, {tie}
    ret %r
}}""")
for tie in ("evenrank","towardzero"):
    for i,(a,b) in enumerate([(L,L),(L,L+1),(L+1,-L),(H,-H),(H,H),(H,-L),(L,-H),
                               (-H,L),(1,1),(L-1,1),(H,-H+1)]):
        for e in (-9841,0,9840):
            # Low magnitudes normalize away from Emin; the actual pair is
            # always supplied by the reference literal parser.
            binary(f"sum-{tie}-{i}-{e}","fadd",a,e,b,e,tie)
    for gap in (17,18,19):
        for s in (1,-1):
            binary(f"gap-{tie}-{gap}-{s}","fadd",s*L,30,-s*H,30-gap,tie)
    for i,(a,b) in enumerate([(H,H),(H,L),(L,L),(H,-H),(1,H),(1,1),(L+1,H-1)]):
        for e,f in ((-9841,0),(0,0),(9840,18)):
            binary(f"mul-{tie}-{i}-{e}","fmul",a,e,b,f,tie)
rng=random.Random(61202)
for i in range(40):
    binary(f"seed-{i}","fmul",rng.randrange(L,H+1)*rng.choice((-1,1)),
           rng.randint(-18,18),rng.randrange(L,H+1)*rng.choice((-1,1)),
           rng.randint(-18,18),("evenrank","towardzero")[i%2])
add("sum-loop","var a: float = 1.0; for i in 1...100 { a += 0.125; } return a;","triad")
add("mul-loop","var a: float = 1.0; for i in 1...100 { a *= 1.015625; } return a;","triad")
add("scalar-orbit","""let cr: float = -0.75; let ci: float = 0.1;
var x: float = 0.0; var y: float = 0.0;
for n in 1...200 {
    let nx: float = x*x-y*y+cr;
    y = 2.0*x*y+ci; x = nx;
    if x*x+y*y > 4 { return n }
}
return 0;""","triad")
(extra/"cases.txt").write_text("\n".join(manifest)+"\n")
emit(extra,False)
emit(extra,True)
for line in manifest:
    name=line.split()[0]
    expected=json.loads((extra/name/"oracle.json").read_text())
    tasks.append(("boundaries",name,False,expected,None))

# Explicit CLI/API parity for all supported profile combinations.
for group,name in (("float27","source"),("wide","mul"),("wide","product"),("boundaries","scalar-orbit")):
    folder=out/group
    args=next(x.split() for x in (folder/"cases.txt").read_text().splitlines() if x.split()[0]==name)
    cmd=["dotnet",cli,"emit-native",folder/name/("input."+args[2]),args[1],"--float27","--optimize-float27"]
    if len(args)>3 and args[3]=="arrays":
        cmd.append("--dynamic-arrays")
    if subprocess.check_output(cmd)!=(folder/name/"optimized.tas").read_bytes():
        raise ValueError(("CLI/API mismatch",group,name))

for flags,reason in (
    (["--optimize-float27"],"--optimize-float27 requires --float27."),
    (["--float27","--optimize-float27","--optimize-float27"],"Specify --optimize-float27 only once."),
):
    p=subprocess.run(["dotnet",cli,"emit-native",out/"wide/mul/input.triad",*flags],
                     capture_output=True,text=True)
    if p.returncode!=2 or reason not in p.stderr:
        raise ValueError(("CLI rejection mismatch",flags,p.returncode,p.stderr))

def pair(task):
    group,name,wide,expected,baseline=task
    folder=out/group/name
    if baseline is None:
        baseline=run(folder,folder/"native.tas",False)
    else:
        baseline=dict(baseline,assemblyBytes=(folder/"native.tas").stat().st_size)
    # The R6D gap-18 shortcut predated the nonuniform spacing boundary.
    # Only these explicitly known cases may disagree in the reference.
    old_actual=result(baseline,wide)
    known_gap=group=="boundaries" and name.startswith("gap-") and "-18-" in name
    if old_actual!=expected and not known_gap:
        raise ValueError(("reference mismatch",group,name,old_actual,expected))
    if known_gap and old_actual==expected:
        raise ValueError(("expected R6D boundary discrepancy missing",name))
    new=run(folder,folder/"optimized.tas",True)
    if result(new,wide)!=expected:
        raise ValueError(("optimized mismatch",group,name,result(new,wide),expected))
    if any(new[k]!=baseline[k] for k in COUNTS):
        raise ValueError(("unexpected guest RAM profile change",group,name))
    return group,name,dict(reference=baseline,optimized=new,expected=expected,
                           referenceMatches=old_actual==expected)

report={}
with ThreadPoolExecutor(max_workers=3) as pool:
    for group,name,row in pool.map(pair,tasks):
        report.setdefault(group,{})[name]=row
        if sum(map(len,report.values()))%100==0:
            print("Paired",sum(map(len,report.values())),flush=True)
(out/"report.json").write_text(json.dumps(report,indent=2)+"\n")
if len(sys.argv)>3 and json.loads(Path(sys.argv[3]).read_text())!=report:
    raise SystemExit("R6G reference report differs")
for group,rows in report.items():
    before=sum(r["reference"]["steps"] for r in rows.values())
    after=sum(r["optimized"]["steps"] for r in rows.values())
    print(f"{group}: {len(rows)} cases, {before} -> {after} guest steps ({100*(1-after/before):.2f}% reduction)")
print("PASS",sum(map(len,report.values())),"paired cases, all optimized results match; RAM counters unchanged")
