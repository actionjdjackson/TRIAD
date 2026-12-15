#!/usr/bin/env python3
"""IO1E2: runtime register-injection tests. Fixture mode != TRIAD-emitted mode."""
import argparse
import hashlib
import itertools
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys

HERE = Path(__file__).resolve().parent

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def execute(cmd, cwd):
    p = subprocess.run([str(x) for x in cmd], cwd=cwd, text=True,
                       capture_output=True, timeout=60)
    return dict(command=[str(x) for x in cmd], exit=p.returncode,
                stdout=p.stdout, stderr=p.stderr)

def save(path, obj):
    with path.open('x', encoding='utf-8') as f:
        json.dump(obj, f, indent=2, ensure_ascii=False)
        f.write('\n')

def require(condition, message):
    if not condition:
        raise RuntimeError(message)

def expected_add(args):
    if len(args) != 2: return (15, 0)
    if any(abs(v) > 4 for v in args): return (14, 0)
    n = sum(args)
    return (0, n) if -4 <= n <= 4 else (1, 0)

def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--r2r', required=True, type=Path)
    ap.add_argument('--original-r2r', type=Path, help='Optional original binary for exact legacy comparison')
    ap.add_argument('--cli', type=Path, help='Built triad.dll; if omitted use handwritten assembly fixtures')
    ap.add_argument('--out', required=True, type=Path)
    a = ap.parse_args()
    exe = a.r2r.resolve(strict=True)
    cli = a.cli.resolve(strict=True) if a.cli else None
    original = a.original_r2r.resolve(strict=True) if a.original_r2r else None
    out = a.out.resolve(); out.mkdir(parents=True, exist_ok=False)
    environment = dict(mode='triad-emitted' if cli else 'handwritten-fixtures',
                       simulator_sha256=digest(exe), cli_sha256=digest(cli) if cli else None,
                       original_simulator_sha256=digest(original) if original else None)
    save(out/'environment.json', environment)
    probes = []
    for vals in list(itertools.product(range(-4,5), repeat=2)) + [(5,0),(-5,0),(0,5),(0,-5),(-2147483648,0),(2147483647,0),(),(3,),(1,2,3),(1,2,3,4)]:
        probes.append(('add', vals, expected_add(vals)))
    for vals in [(9,2,4,1),(2,9,1,4),(1,2,3,4),(-2,4,-5,1),(0,0,0,0)]:
        probes.append(('four', vals, (0,vals[0]-vals[1]+vals[2]-vals[3])))
    probes += [('four',(1,2,3),(15,0)),('four',(0,0,0,265721),(14,0)),
               ('four',(265720,-1,0,0),(1,0)),('four',(0,0,-265720,1),(1,0)),
               ('four',(265720,0,1,0),(1,0)),('four',(-265720,0,0,1),(1,0))]
    for s, flag in itertools.product([-1,0,1],[0,1]):
        probes.append(('domains',(s,flag),(0,s)))
    for vals in [(2,0),(-2,0),(0,2),(0,-1)]:
        probes.append(('domains',vals,(14,0)))
    records = []; images = {}
    for name in ('add','four','domains','legacy'):
        folder = out/name; folder.mkdir()
        asm = folder/(name+'.s')
        if cli and name != 'legacy':
            source = folder/(name+'.triad'); shutil.copyfile(HERE/'fixtures'/source.name,source)
            result = execute(['dotnet',cli,'emit-r2r',source,'--register-entry'],folder)
            save(folder/'emission.json',result)
            require(result['exit']==0 and not result['stderr'] and result['stdout'].strip(),f'{name}: TRIAD emission failed')
            asm.write_text(result['stdout'],encoding='utf-8')
        else:
            shutil.copyfile(HERE/'fixtures'/asm.name,asm)
    for idx,(name,vals,expected) in enumerate(probes):
        folder=out/name; asm=folder/(name+'.s'); before=digest(asm)
        for ext in ('.bas','.mbo','.tas'):
            (folder/(name+ext)).unlink(missing_ok=True)
        r=execute([exe,asm.name,'--entry',*vals],folder)
        parsed=re.findall(r'^TABI_ENTRY (RV32I|REBEL6) status=(-?\d+) value=(-?\d+)\s*$',r['stdout'],re.M)
        hashes={ext:digest(folder/(name+ext)) for ext in ('.s','.bas','.mbo','.tas') if (folder/(name+ext)).is_file()}
        expected_rows=[('RV32I',str(expected[0]),str(expected[1])),('REBEL6',str(expected[0]),str(expected[1]))]
        valid=r['exit']==0 and not r['stderr'] and parsed==expected_rows and len(hashes)==4 and before==hashes.get('.s')
        if name not in images: images[name]=hashes
        valid=valid and images[name]==hashes
        rec=dict(id=idx,program=name,inputs=vals,expected=expected,observed=parsed,artifact_hashes=hashes,passed=valid,**r)
        records.append(rec); save(out/f'probe-{idx:03d}.json',rec)
    # Malformed transport must fail before parsing or assembly; not a language range trap.
    transport=[]
    for idx,vals in enumerate([('x','0'),('1.5','0'),('2147483648','0'),('-2147483649','0'),('1','2','3','4','5'),('1junk','0')]):
        folder=out/f'transport-{idx}';folder.mkdir();shutil.copyfile(out/'add/add.s',folder/'add.s')
        r=execute([exe,'add.s','--entry',*vals],folder)
        valid=r['exit']==2 and 'TABI_ENTRY' not in r['stdout'] and not any(folder.glob('*.mbo'))
        rec=dict(inputs=vals,passed=valid,**r);transport.append(rec);save(folder/'result.json',rec)
    folder=out/'legacy'
    legacy=execute([exe,'legacy.s'],folder)
    legacy['artifact_hashes']={ext:digest(folder/('legacy'+ext)) for ext in ('.s','.bas','.mbo','.tas')}
    legacy['passed']=legacy['exit']==0 and not legacy['stderr'] and 'TABI_ENTRY' not in legacy['stdout'] and 'RV32I TEST PASSED' in legacy['stdout'] and 'REBEL-6 TEST PASSED' in legacy['stdout']
    if original:
        orig=execute([original,'legacy.s'],folder)
        orig['artifact_hashes']={ext:digest(folder/('legacy'+ext)) for ext in ('.s','.bas','.mbo','.tas')}
        legacy['original']=orig
        legacy['passed'] &= all(legacy[k]==orig[k] for k in ('exit','stdout','stderr','artifact_hashes'))
    save(folder/'comparison.json',legacy)
    summary=dict(**environment,probes=len(records),passed=sum(r['passed'] for r in records),
                 cpu_observations=2*len(records),transport_passed=sum(r['passed'] for r in transport),transport_total=len(transport),
                 legacy_passed=legacy['passed'],legacy_original_compared=bool(original),unchanged_artifacts=images,
                 direct_native_rebel6_executed=False,physical_hardware_executed=False)
    save(out/'summary.json',summary)
    print(json.dumps(summary,indent=2))
    return 0 if all(r['passed'] for r in records+transport) and legacy['passed'] else 1

if __name__=='__main__':
    sys.exit(main())
