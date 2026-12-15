#!/usr/bin/env python3
"""TB-3A runtime adapter protocol and evidence runner. No source rankings."""
import argparse
import collections
import hashlib
import itertools
import json
import platform
import re
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
REPO = ROOT.parents[1]
HOST = HERE / 'triad-host'
MANIFEST = HERE / 'runtime-manifest.json'
LOCK = HERE / 'tb3a-lock.json'
REF = ROOT / 'TB2D/contract-manifest.json'
VERSION = 'TB-3A-v1.0'


def require(ok, message):
    if not ok:
        raise ValueError(message)


def read(path):
    return json.loads(path.read_text(encoding='utf8'))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def save(path, data):
    with path.open('x', encoding='utf8') as f:
        json.dump(data, f, indent=2, ensure_ascii=False, allow_nan=False)
        f.write('\n')


def probe(id, contract, mode, a, b, status, value=None, trace=(), diagnostic=None, reference=None):
    return dict(id=id, contract=contract, mode=mode, arguments=[a,b], reference=reference,
                expected=dict(status=status, stage='construction' if status=='reject-input' else 'execution',
                              value=value, trace=list(trace)), triad_diagnostic=diagnostic)


def inventory():
    """Regenerate all runtime expectations independently and reconcile frozen TB2D."""
    ref = read(REF)['probes']
    require(len(ref)==183 and len({r['id'] for r in ref})==183, 'Unexpected frozen probe inventory')
    result = []
    for r in ref:
        if r['status']=='reject':
            continue
        c, kind, ident = r['contract'], r['kind'], r['id']
        trace = []
        if c=='B01' and kind=='core':
            a,b = (r['inputs'][k] for k in ('a','b')); mode='add'; n=a+b
        elif c=='B02' and kind=='core':
            a,b = (r['inputs'][k] for k in ('selector','start')); mode='select'; n=0 if a==0 else a+b
        elif c=='B02' and kind=='trace':
            i,j = map(int,ident.split('-')[1:]); a,b=i-1,j-4; mode='trace'; n=0 if a==0 else a+b
            trace=[('negative','zero','positive')[a+1]]
        elif c=='B03' and kind=='core':
            a,b = (r['inputs'][k] for k in ('a','b')); mode=r['inputs']['mode']
            require(mode in ('std','Consensus'),'Unknown algebra'); n=min(a,b) if mode=='std' else a if a==b else 0
        elif c=='B03' and kind=='scope':
            i,j=map(int,ident.split('-')[1:]); a,b=i-1,j-1; mode='scope'; n=None
            m,k=min(a,b), a if a==b else 0; trace=list(map(str,(m,k,m,k,m)))
        else:
            raise ValueError('Unrecognized reference case: '+ident)
        domains={'B01':(4,4),'B02':(1,4),'B03':(1,1)}[c]
        require(abs(a)<=domains[0] and abs(b)<=domains[1], 'Reference input domain mismatch')
        status='overflow' if n is not None and abs(n)>4 else 'ok'
        value=n if status=='ok' else None
        diagnostic=f'Value {n} does not fit ti<2>.' if status=='overflow' else None
        require((status,value,trace,diagnostic)==(r['status'],r['value'],r['trace'].splitlines(),r['error']),
                'Independent oracle differs from TB2D: '+ident)
        result.append(probe(ident,c,mode,a,b,status,value,trace,diagnostic,ident))
    # Same 16 invalid placements as the frozen static-boundary inventory.
    invalid=[('B01','add',a,b) for a,b in ((5,0),(-5,0),(0,5),(0,-5))]
    invalid += [('B02','select',a,b) for a,b in ((2,0),(-2,0),(0,5),(0,-5))]
    invalid += [('B03',mode,a,b) for mode in ('std','Consensus') for a,b in ((2,0),(-2,0),(0,2),(0,-2))]
    static=[r for r in ref if r['kind']=='static-boundary']
    require(len(static)==len(invalid)==16,'Static boundary inventory mismatch')
    for i,(c,mode,a,b) in enumerate(invalid,1):
        r=static[i-1]; ident=f'boundary-{i:02}'
        require(r['id']==ident and r['contract']==c,'Boundary mapping mismatch')
        fn={'add':'checkedAdd','select':'choose','std':'ordered','Consensus':'agreement'}[mode]
        driver=ROOT/'results/tb2-r1/drivers'/(ident+'.triad')
        require(f'return {fn}({a}, {b});' in driver.read_text(encoding='utf8'),'Boundary driver mapping mismatch')
        limit=4 if c=='B01' else 1
        raw,typ=(a,'ti<2>' if c=='B01' else 'trit') if abs(a)>limit else (b,'trit' if c=='B03' else 'ti<2>')
        result.append(probe(f'dynamic-{i:02}',c,mode,a,b,'reject-input',diagnostic=f'Value {raw} does not fit {typ}.',reference=ident))
    require(len(result)==len({p['id'] for p in result})==178,'Runtime inventory count mismatch')
    require(collections.Counter(p['expected']['status'] for p in result)=={'ok':138,'overflow':24,'reject-input':16},'Outcome inventory mismatch')
    return dict(version=VERSION, reference='TB-2D-v1.0', probes=result)


def templates():
    """Fixed typed-input drivers; raw args never enter TRIAD source."""
    impl=ROOT/'TB2/implementations/triad'
    texts={c:(impl/(c+'.triad')).read_text(encoding='utf8') for c in ('B01','B02','B03')}
    anchor='return s : start - 1 : 0 : start + 1;'
    require(texts['B02'].count(anchor)==1,'Reference selection anchor changed')
    helpers='''func negative(start: ti<2>) -> ti<2> { print("negative"); return start - 1; }
func zero() -> ti<2> { print("zero"); return 0; }
func positive(start: ti<2>) -> ti<2> { print("positive"); return start + 1; }
'''
    traced=helpers+texts['B02'].replace(anchor,'return s : negative(start) : zero() : positive(start);')
    modes=[('B01','add','ti<2>','ti<2>','ti<2>','return checkedAdd(inputA, inputB);',texts['B01']),
           ('B02','select','trit','ti<2>','ti<2>','return choose(inputA, inputB);',texts['B02']),
           ('B02','trace','trit','ti<2>','ti<2>','return choose(inputA, inputB);',traced),
           ('B03','std','trit','trit','trit','return ordered(inputA, inputB);',texts['B03']),
           ('B03','Consensus','trit','trit','trit','return agreement(inputA, inputB);',texts['B03']),
           ('B03','scope','trit','trit','void','scoped(inputA, inputB);',texts['B03'])]
    return {f'{c}-{mode}.triad':src+f'\nfunc main() -> {ret} {{\n    let inputA: {ta} = 0;\n    let inputB: {tb} = 1;\n    {body}\n}}\n'
            for c,mode,ta,tb,ret,body,src in modes}


def verify_inputs():
    p=subprocess.run([sys.executable,str(ROOT/'TB2D/verify_tb2d.py')],cwd=REPO,capture_output=True,text=True,timeout=60)
    require(p.returncode==0,'TB2D verification failed: '+p.stderr)
    lock=read(LOCK)
    require(lock['version']==VERSION and lock['tb2d_lock_sha256']==sha(ROOT/'TB2D/tb2d-lock.json'),'Parent lock mismatch')
    require(all(sha(HERE/k)==v for k,v in lock['files'].items()),'TB3A file integrity mismatch')
    require(read(MANIFEST)==inventory(),'Runtime manifest differs from frozen oracle')
    expected=templates(); folder=HOST/'templates'
    require({p.name for p in folder.glob('*.triad')}==set(expected),'Template inventory mismatch')
    require(all((folder/k).read_text(encoding='utf8')==v for k,v in expected.items()),'Template differs from frozen reference')
    print('TB3A verified: 178 runtime probes (162 admissible-domain + 16 dynamic boundary); 21 static probes remain separate.',flush=True)
    return read(MANIFEST)['probes']


def strict_json(text):
    def pairs(items):
        d={}
        for k,v in items:
            if k in d: raise ValueError('Duplicate JSON key: '+k)
            d[k]=v
        return d
    def bad(x): raise ValueError('Nonfinite JSON number: '+x)
    return json.loads(text,object_pairs_hook=pairs,parse_constant=bad)


def normalize(raw):
    require(raw['exit']==0,'Adapter process did not exit normally')
    require(raw['stderr']=='','Unexpected adapter stderr')
    text=raw['stdout']
    require(text.endswith('\n') and len(text.splitlines())==1,'Expected exactly one JSON response line')
    obj=strict_json(text)
    require(type(obj) is dict and set(obj)=={'status','stage','value','trace','diagnostic'},'Invalid response fields')
    require(obj['status'] in ('ok','overflow','reject-input'),'Invalid status')
    require(obj['stage']==('construction' if obj['status']=='reject-input' else 'execution'),'Invalid stage')
    require(obj['value'] is None or type(obj['value']) is int,'Result must be integer or null')
    require(type(obj['trace']) is list and all(type(x) is str and '\n' not in x and '\r' not in x for x in obj['trace']),'Invalid trace')
    if obj['status']=='ok':
        require(obj['diagnostic'] is None,'Successful result contains diagnostic')
    else:
        require(obj['value'] is None and type(obj['diagnostic']) is str and bool(obj['diagnostic'].strip()),'Missing typed failure diagnostic or unexpected value')
    if obj['status']=='reject-input': require(not obj['trace'],'Rejected input executed a branch')
    return obj


def evaluate(probe,raw,adapter):
    try:
        observed=normalize(raw)
        require({k:observed[k] for k in probe['expected']}==probe['expected'],'Outcome mismatch')
        if adapter=='triad': require(observed['diagnostic']==probe['triad_diagnostic'],'TRIAD diagnostic mismatch')
        return observed, True, None
    except (ValueError,TypeError,KeyError) as e:
        return None, False, str(e)


def command(cmd,timeout=60):
    try:
        p=subprocess.run(cmd,cwd=REPO,capture_output=True,text=True,encoding='utf8',timeout=timeout)
        return dict(exit=p.returncode,stdout=p.stdout,stderr=p.stderr)
    except (OSError,subprocess.TimeoutExpired,UnicodeError) as e:
        return dict(exit=None,stdout='',stderr=str(e))


def run_case(p,prefix,adapter):
    cmd=[*prefix,p['contract'],p['mode'],*map(str,p['arguments'])]
    raw=command(cmd,60); normalized,passed,reason=evaluate(p,raw,adapter)
    return dict(probe=p,command=cmd,raw=raw,normalized=normalized,passed=passed,reason=reason)


def summary(rows):
    groups={}
    for r in rows:
        p=r['probe']; key=p['contract']+(' / dynamic-boundary' if p['expected']['status']=='reject-input' else ' / admissible-domain')
        g=groups.setdefault(key,{'total':0,'passed':0});g['total']+=1;g['passed']+=int(r['passed'])
    return dict(total=len(rows),passed=sum(r['passed'] for r in rows),groups=groups,
                publication_gate='pending executable negative controls, source accounting review, static capability mapping and all comparator runs')


def verify_run(folder,probes):
    env=read(folder/'environment.json'); rows=read(folder/'verification.json')
    require(env['version']==VERSION and env['manifest_sha256']==sha(MANIFEST) and env['lock_sha256']==sha(LOCK),'Run identity mismatch')
    require(len(rows)==len(probes),'Run coverage mismatch')
    for p,r in zip(probes,rows):
        require(p==r['probe'] and r['command']==[*env['command_prefix'],p['contract'],p['mode'],*map(str,p['arguments'])],'Probe or command drift')
        observed,passed,reason=evaluate(p,r['raw'],env['adapter'])
        require((observed,passed,reason)==(r['normalized'],r['passed'],r['reason']),'Recorded evaluation drift')
    s=summary(rows);require(s==read(folder/'summary.json'),'Summary drift')
    print(f"Archived {env['adapter']} results: {s['passed']}/{s['total']} passed; not a fresh execution.")
    return int(s['passed']!=s['total'])


def main():
    ap=argparse.ArgumentParser(description=__doc__)
    group=ap.add_mutually_exclusive_group(required=True)
    group.add_argument('--oracle-only',action='store_true');group.add_argument('--out',type=Path);group.add_argument('--verify-run',type=Path)
    ap.add_argument('--adapter',default='triad',choices=['triad','cpp','rust','swift','julia','python'])
    ap.add_argument('--command-json',help='JSON array of adapter command prefix; four probe args appended')
    ap.add_argument('--source',action='append',type=Path,default=[],help='Comparator implementation/adapter file to hash; repeat for every authored file')
    ap.add_argument('--toolchain',help='Comparator version and build flags (required for non-TRIAD runs)')
    ap.add_argument('--jobs',type=int,default=1)
    args=ap.parse_args();probes=verify_inputs()
    if args.oracle_only:return 0
    if args.verify_run:return verify_run(args.verify_run,probes)
    require(1<=args.jobs<=8,'jobs must be 1..8')
    if args.adapter=='triad':
        require(not args.command_json and not args.source and not args.toolchain,'Use the pinned TRIAD host configuration')
        dll=HOST/'bin/Release/net10.0/Tb3aHost.dll';require(dll.is_file(),'Build the TB3A host in Release first')
        prefix=['dotnet',str(dll),str(HOST/'templates')]
        artifacts=sorted(dll.parent.glob('*.dll'))
        sources=[HOST/'Program.cs',HOST/'RuntimeBoundary.cs',HOST/'Tb3aHost.csproj',*sorted((HOST/'templates').glob('*.triad')),*sorted((ROOT/'TB2/implementations/triad').glob('*.triad'))]
        toolchain=command(['dotnet','--version']);require(toolchain['exit']==0,'dotnet version failed')
    else:
        require(args.command_json and args.source and args.toolchain,'Comparator requires command, all authored source files and toolchain metadata')
        prefix=strict_json(args.command_json);require(type(prefix) is list and prefix and all(type(x) is str and x for x in prefix),'Invalid command prefix')
        sources=[p.resolve() for p in args.source];artifacts=[];toolchain=args.toolchain
    require(len(sources)==len(set(sources)) and all(p.is_file() for p in sources),'Invalid source inventory')
    env=dict(version=VERSION,adapter=args.adapter,manifest_sha256=sha(MANIFEST),lock_sha256=sha(LOCK),
             commit=command(['git','rev-parse','HEAD']),status=command(['git','status','--porcelain']),
             platform=platform.platform(),python=platform.python_version(),toolchain=toolchain,command_prefix=prefix,
             sources={str(p):sha(p) for p in sources},assemblies={p.name:sha(p) for p in artifacts},
             boundary_model='host-constructed typed TIR slots' if args.adapter=='triad' else 'adapter-declared runtime construction')
    out=args.out.resolve();out.mkdir(parents=True,exist_ok=False);save(out/'environment.json',env)
    with ThreadPoolExecutor(args.jobs) as pool:
        rows=list(pool.map(lambda p:run_case(p,prefix,args.adapter),probes))
    save(out/'verification.json',rows);s=summary(rows);save(out/'summary.json',s)
    for k,v in s['groups'].items(): print(k, f"{v['passed']}/{v['total']}")
    for r in rows:
        if not r['passed']: print('FAIL',r['probe']['id'],r['reason'],repr(r['raw'])[:500])
    print(f"{s['passed']}/{s['total']} passed; no source ranking authorized.")
    return int(s['passed']!=s['total'])


if __name__=='__main__':
    try: sys.exit(main())
    except (ValueError,OSError,KeyError,TypeError,subprocess.TimeoutExpired) as e: sys.exit('TB3A: '+str(e))
