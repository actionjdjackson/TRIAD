"""Differential tests for the opt-in dynamic native profile."""
import hashlib
import json
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'verification/r6c2d'))
from check_ram import execute, extract, MODES

CLI = ROOT / 'src/TRIAD.Cli/bin/Release/net10.0/triad.dll'
BUILD = Path(sys.argv[1]).resolve()
OUT = BUILD / 'dynamic'
OUT.mkdir()
prefix = 'var a: [ti<12>] = [4,7]; '
fixed = 'var a: ti<12>[3=] = [1]; '
cases = {
    'alias': (prefix+'var b: [ti<12>] = a; a.push(42); return b[2];',42),
    'reserve': (prefix+'var b: [ti<12>] = a; b.reserve(9); return a.capacity;',9),
    'copy': (prefix+'var b: [ti<12>] := a; b[0]=20; return a[0];',4),
    'method': (prefix+'var b: [ti<12>] = a.copy(); a.push(2); return b.count;',2),
    'runtime': ('let n: ti<12> = 5; var a: ti<12>[n] = [2]; return a.capacity;',5),
    'grow': (prefix+'a.push(8); return a.capacity;',6),
    'keep': (prefix+'a.push(8); a.pop; return a.capacity;',6),
    'nested': (prefix+'a.push(a.pop); return a[1];',7),
    'zero': ('var a: ti<12>[0] = []; a.push(9); return a[0];',9),
    'self': (prefix+'a.push(a); return a[3];',7),
    'popmany': (prefix+'var b: [ti<12>] = a.pop(2); return b[0]+b[1];',11),
    'slice': (prefix+'var b: [ti<12>] = a.slice(1,1); b[0]=8; return a[1];',7),
    'concat': (prefix+'var b: [ti<12>] = a + a; return b[2];',4),
    'snapshot': (prefix+'var s: ti<12> = 0; for n in a { a[1]=99; s+=n; } return s;',11),
    'fixed': (fixed+'a[1]=9; return a[1]+a[2];',9),
    'capped': ('var a: ti<12>[1!] = []; a.push(7); a.pop; a.push(3); return a[0];',3),
    'bool': ('var a: [bool] = []; a.push(true); return a.pop;',1),
    'trit': ('var a: [trit] = []; a.push(-1); return a.pop;',-1),
    'reuse': ('var s: ti<12> = 0; for i in 1...300 { var a: ti<12>[64] = [1]; s+=a[0]; } return s;',300),
    'loop': (prefix+'var b: [ti<12>] = a; for i in 1...40 { a.push(i); } return b[41];',40),
    'negative': ('let n: ti<12> = -1; var a: ti<12>[n] = []; return a.count;',0,8),
    'oversize': ('var a: ti<12>[1=] = [1,2]; return a.count;',0,8),
    'exhaust': ('var a: ti<12>[6385] = []; return a.count;',0,9),
    'exact': ('var a: ti<12>[6384] = []; return a.capacity;',6384),
    'staging': (prefix+'a.reserve(6383); return a.capacity;',0,9),
    'pushfixed': (fixed+'a.push(1); return a.count;',0,10),
    'popfixed': (fixed+'a.pop; return a.count;',0,10),
    'bulkfixed': (fixed+'a.push([2]); return a.count;',0,10),
    'popmanyfixed': (fixed+'a.pop(1); return a.count;',0,10),
    'copyfixed': (fixed+'var b: [ti<12>] := a; b.push(1); return b.count;',0,10),
    'capfull': ('var a: ti<12>[1!] = [1]; a.push(2); return a.count;',0,10),
    'empty': ('var a: [ti<12>] = []; return a.pop;',0,10),
    'index': ('var a: ti<12>[5] = [1]; return a[1];',0,10),
    'limit': (prefix+'a.push(7); return a[0];',0,2),
}
for n,expected in [(6376,(6,)),(6377,(4,)),(6379,(3,)),(6380,(0,9))]:
    # Force the large buffer to remain live across growth.
    cases['fallback'+str(n)] = (f'var a: ti<12>[2] = [4,7]; var b: ti<12>[{n}] = [0]; a.push(8); a[0]=b[0]; return a.capacity;',*expected)
cases['simultaneous'] = (prefix+'var b: ti<12>[6383] = [1]; return a[0]+b[0];',0,9)
cases['odd'] = ('var a: ti<12>[3] = [1,2,3]; var b: ti<12>[6376] = [0]; a.push(8); a[0]=b[0]; return a.capacity;',5)
cases['spill'] = (''.join(f'var b{i}: [ti<12>] = [{i}]; ' for i in range(24))+
                  'b0.push(99); return '+'+'.join(f'b{i}[0]' for i in range(24))+';',276)
cases['aliasloop'] = (prefix+'var b: [ti<12>] = a; for i in 1...10 { a.push(i); b[0]=i; } return a[0]+b[11];',20)
cases['fixedempty'] = (fixed+'a.push([]); a.pop(0); return a.count;',3)
cases['reservefixed'] = (fixed+'a.reserve(4); return a.count;',0,10)
cases['reservebad'] = (prefix+'a.reserve(-1); return a.count;',0,8)
cases['bulkzero'] = ('var a: [ti<12>] = []; a.push([1,2,3]); return a[2];',3)
cases['poprange'] = (prefix+'a.pop(3); return a.count;',0,10)
cases['copygrow'] = (prefix+'a.reserve(9); var b: [ti<12>] := a; b.push(6); return b.capacity;',9)
cases['temporary'] = (prefix+'var b: ti<12>[6376] = [0]; a.push(8); a[0]=b[0]; return a.capacity;',6)
cases['runtimepop'] = ('var ns: [ti<12>] = [4,7]; var a: ti<12>[ns.pop] = [ns.pop]; return a.capacity;',7)

def check(name):
    source, value, *status = cases[name]
    code = status[0] if status else 0
    folder = OUT / name
    folder.mkdir()
    path = folder / 'example.triad'
    path.write_text(source)
    budget = '2' if name == 'limit' else '100000'
    def cli(action, *args):
        p = subprocess.run(['dotnet',CLI,action,path,budget,'--dynamic-arrays',*args],
                           text=True,capture_output=True,timeout=60)
        (folder / (action+'.txt')).write_text(p.stdout+p.stderr)
        return p
    asm = cli('emit-native')
    if asm.returncode:
        return name,asm.stderr
    tas = folder / 'native.tas'
    tas.write_text(asm.stdout)
    # The interpreter retains even dead temporaries. Check that difference
    # explicitly before using its unbounded result as the semantic oracle.
    reclaim = name in ('reuse','temporary')
    if reclaim:
        retained = cli('run','--max-cells','6384')
        (folder/'retained.txt').write_text(retained.stdout+retained.stderr)
        if name=='reuse' and (retained.returncode!=1 or 'MemoryLimitExceeded' not in retained.stderr):
            return name,'expected retention exhaustion'
        if name=='temporary' and (retained.returncode or not retained.stdout.startswith('4 :')):
            return name,'expected retained temporary to change fallback'
    ref = cli('run','--max-cells','1000000' if reclaim else '6384')
    if code:
        reason = {8:'InvalidAllocationSize',9:'MemoryLimitExceeded',10:'IndexOutOfBounds',2:'Execution'}[code]
        if ref.returncode != 1 or reason not in ref.stderr:
            return name, 'oracle '+ref.stdout+ref.stderr
    elif ref.returncode or ref.stdout.split(' :')[0].strip() not in (str(value), 'true' if value==1 else str(value)):
        return name,'oracle '+ref.stdout+ref.stderr
    profiles = []
    for mode in MODES:
        run = execute(BUILD/'direct',tas,mode,folder)
        if run.returncode:
            return name,run.stdout[-250:]
        row = extract(run.stdout,mode)
        if (row['value'],row['status']) != (value,code):
            return name,str(row)
        profiles.append(row)
    if profiles.count(profiles[0])!=3:
        return name,'mode mismatch'
    if name=='spill' and not (row['spillReads'] and row['spillWrites']):
        return name,'spill path not exercised'
    if name=='reuse' and row['initializedWords'] > 10:
        return name,'descriptor or payload addresses not reused'
    return name,dict(profiles[0],sha256=hashlib.sha256(asm.stdout.encode()).hexdigest())

with ThreadPoolExecutor(max_workers=3) as pool:
    rows = dict(pool.map(check,cases))
bad = {k:v for k,v in rows.items() if isinstance(v,str)}
if bad:
    raise SystemExit(bad)
(OUT/'report.json').write_text(json.dumps(rows,indent=2)+'\n')
if len(sys.argv)>2 and json.loads(Path(sys.argv[2]).read_text())!=rows:
    raise SystemExit('Dynamic reports differ')
print(f'PASS {len(rows)} dynamic cases across three memory modes')
