#!/usr/bin/env python3
"""Direct native REBEL-6 assembly simulation, independent mathematical oracle."""
import argparse, hashlib, itertools, json, re, shutil, subprocess, sys
from pathlib import Path
HERE=Path(__file__).resolve().parent

def sha(p): return hashlib.sha256(p.read_bytes()).hexdigest()
def save(p,o):
    with p.open('x',encoding='utf-8') as f: json.dump(o,f,indent=2); f.write('\n')
def run(cmd,cwd,stdin=None):
    cmd=list(map(str,cmd))
    try:
        p=subprocess.run(cmd,cwd=cwd,input=stdin,text=True,capture_output=True,timeout=60)
        return dict(command=cmd,exit=p.returncode,stdout=p.stdout,stderr=p.stderr)
    except subprocess.TimeoutExpired:
        return dict(command=cmd,exit=None,stdout='',stderr='Timeout')
def expected(name,args):
    bounds={'add':[4,4],'four':[265720]*4,'domains':[1,(0,1)],'neg':[4],'cmp':[4,4],'lazy':[1,4]}[name]
    if len(args)!=len(bounds): return (15,0)
    for v,b in zip(args,bounds):
        lo,hi=b if isinstance(b,tuple) else (-b,b)
        if not lo<=v<=hi: return (14,0)
    if name=='add': n=sum(args); intermediates=[n]; limit=4
    elif name=='four':
        a,b,c,d=args; intermediates=[a-b,c-d,a-b+c-d]; n=intermediates[-1]; limit=265720
    elif name=='domains': return (0,args[0])
    elif name=='neg': return (0,-args[0])
    elif name=='cmp': return (0,(args[0]>args[1])-(args[0]<args[1]))
    else:
        s,v=args; n=v+s if s else 0; intermediates=[n]; limit=4
    return (1,0) if any(abs(x)>limit for x in intermediates) else (0,n)

def cases():
    yield from [('add',v) for v in itertools.product(range(-4,5),repeat=2)]
    yield from [('add',v) for v in [(5,0),(-5,0),(0,5),(0,-5),(-2147483648,0),(2147483647,0),(),(3,),(1,2,3),(1,2,3,4)]]
    yield from [('four',v) for v in [(9,2,4,1),(2,9,1,4),(1,2,3,4),(-2,4,-5,1),(0,0,0,0),(1,2,3),(0,0,0,265721),(265720,-1,0,0),(0,0,-265720,1),(265720,0,1,0),(-265720,0,0,1)]]
    yield from [('domains',v) for v in itertools.product([-1,0,1],[0,1])]
    yield from [('domains',v) for v in [(2,0),(-2,0),(0,2),(0,-1)]]
    yield from [('neg',(v,)) for v in range(-5,6)]
    yield ('neg',())
    yield from [('cmp',v) for v in itertools.product(range(-4,5),repeat=2)]
    yield from [('cmp',v) for v in [(5,0),(0,-5),(0,)]]
    yield from [('lazy',v) for v in itertools.product([-1,0,1],range(-4,5))]
    yield from [('lazy',v) for v in [(2,0),(0,5),(1,)]]

def observe(r):
    rows=re.findall(r'^TABI_NATIVE REBEL6 status=(-?\d+) value=(-?\d+)$',r['stdout'],re.M)
    ops=re.findall(r'^TABI_NATIVE_OP ([a-z.]+) (\d+)$',r['stdout'],re.M)
    steps=re.findall(r'^TABI_NATIVE_STEPS (\d+)$',r['stdout'],re.M)
    valid=(r['exit']==0 and not r['stderr'] and len(rows)==1 and len(steps)==1 and len(dict(ops))==len(ops) and all(x.endswith('.t') and int(n)>0 for x,n in ops) and dict(ops).get('ecall.t')=='1' and sum(int(n) for _,n in ops)==int(steps[0]) and 'TABI_ENTRY' not in r['stdout'])
    return (tuple(map(int,rows[0])) if len(rows)==1 else None), dict(ops), valid

def main():
    ap=argparse.ArgumentParser(description=__doc__); ap.add_argument('--r2r',required=True,type=Path); ap.add_argument('--cli',type=Path); ap.add_argument('--workbench-dll',type=Path); ap.add_argument('--out',required=True,type=Path); a=ap.parse_args()
    exe=a.r2r.resolve(strict=True); cli=a.cli.resolve(strict=True) if a.cli else None; wb=a.workbench_dll.resolve(strict=True) if a.workbench_dll else None
    out=a.out.resolve(); out.mkdir(parents=True,exist_ok=False)
    env=dict(mode='triad-emitted' if cli else 'handwritten-fixtures',simulator_sha256=sha(exe),cli_sha256=sha(cli) if cli else None,workbench_sha256=sha(wb) if wb else None,patch_sha256=sha(HERE/'R2R-IO1E3.patch'),r2r_base='b83a384804da7fd30cb35410a6a7a9adeec8a78a')
    save(out/'environment.json',env); images={}; encoded={}; records=[]
    names=('add','four','domains','neg','cmp','lazy')
    for name in names:
        d=out/name; d.mkdir(); asm=d/(name+'.tas')
        if cli:
            src=d/(name+'.triad'); shutil.copyfile(HERE/'fixtures'/src.name,src)
            r=run(['dotnet',cli,'emit-native',src,'--register-entry'],d);save(d/'emission.json',r)
            if r['exit']!=0 or r['stderr'] or not r['stdout'].strip(): raise RuntimeError(f'Emission failed: {name}; see {d}/emission.json')
            asm.write_text(r['stdout'],encoding='utf-8')
        else: shutil.copyfile(HERE/'fixtures'/asm.name,asm)
        images[name]=sha(asm)
        if wb:
            r=run(['dotnet',wb,'rebel6','asm','-'],d,asm.read_text()); save(d/'workbench-asm.json',r)
            words=r['stdout'].splitlines()
            if r['exit']!=0 or r['stderr'] or not words or not all(re.fullmatch(r'[-+0]{32}',w) for w in words): raise RuntimeError(f'Workbench assembly failed: {name}')
            machine=d/'machine.trits';machine.write_text(r['stdout']);encoded[name]=sha(machine)
            dec=run(['dotnet',wb,'rebel6','dis','-'],d,r['stdout']);save(d/'workbench-dis.json',dec)
            rt=run(['dotnet',wb,'rebel6','asm','-'],d,dec['stdout']);save(d/'workbench-roundtrip.json',rt)
            if dec['exit']!=0 or rt['exit']!=0 or dec['stderr'] or rt['stderr'] or rt['stdout'].splitlines()!=words: raise RuntimeError(f'Workbench round trip failed: {name}')
    for idx,(name,vals) in enumerate(cases()):
        folder=out/name;asm=folder/(name+'.tas');want=expected(name,vals);r=run([exe,asm.name,'--native-entry',*vals],folder); got,ops,valid=observe(r)
        valid=valid and got==want and sha(asm)==images[name] and (name not in encoded or sha(folder/'machine.trits')==encoded[name])
        rec=dict(program=name,inputs=vals,expected=want,observed=got,opcounts=ops,assembly_sha256=sha(asm),passed=valid,**r); records.append(rec);save(out/f'probe-{idx:03d}.json',rec)
    # Standalone low-level word-boundary tests: deliberately distinct from compiler-generated ti<12> checks.
    low=[]; maxword=(3**24-1)//2
    for name,body,want in [('add-wrap',f'li.t x32, {maxword}\nli.t x33, 1\nadd.t a1, x32, x33',-maxword),('sub-wrap',f'li.t x32, {-maxword}\nli.t x33, 1\nsub.t a1, x32, x33',maxword),('addi-wrap',f'li.t x32, {maxword}\naddi.t a1, x32, 1',-maxword),('negate-word',f'li.t x32, {-maxword}\nsti.t a1, x32',maxword)]:
        d=out/name;d.mkdir();p=d/'test.tas';p.write_text('.text\nmain:\n'+body+'\nli.t a2, 0\naddi.t a0, a2, 0\nli.t a7, 93\necall.t\n');r=run([exe,p.name,'--native-entry'],d);got,ops,valid=observe(r);rec=dict(expected=(0,want),observed=got,passed=valid and got==(0,want),**r);low.append(rec);save(d/'result.json',rec)
    # Refuse malformed transport, unsupported instructions and invalid exit/fallthrough.
    neg=[]
    for idx,vals in enumerate([('x',),('1.5',),('2147483648',),('-2147483649',),('1','2','3','4','5'),('1junk',)]):
        r=run([exe,(out/'add/add.tas'),'--native-entry',*vals],out);rec=dict(passed=r['exit']==2 and 'TABI_NATIVE REBEL6' not in r['stdout'],**r);neg.append(rec);save(out/f'transport-{idx}.json',rec)
    bad_sources=['add x32, a0, a1','sti.t x32, a0, a1','addi.t x32, a0, 265721','jal.t zero, missing','li.t a7, 92\necall.t','li.t a1, 1','li.t x365, 1','li.t x32, 141214768241']
    for idx,body in enumerate(bad_sources):
        p=out/f'bad-{idx}.tas';p.write_text('.text\nmain:\n'+body+'\n');r=run([exe,p.name,'--native-entry'],out);rec=dict(passed=r['exit']==3 and 'TABI_NATIVE REBEL6' not in r['stdout'],**r);neg.append(rec);save(out/f'bad-{idx}.json',rec)
    summary=dict(**env,probes=len(records),passed=sum(r['passed'] for r in records),per_program={n:dict(total=sum(r['program']==n for r in records),passed=sum(r['program']==n and r['passed'] for r in records)) for n in names},word_tests=len(low),word_passed=sum(r['passed'] for r in low),rejections=len(neg),rejections_passed=sum(r['passed'] for r in neg),assembly_hashes=images,workbench_encoded_hashes=encoded,machine_code_executed=False,physical_hardware_executed=False)
    save(out/'summary.json',summary); print(json.dumps(summary,indent=2));return 0 if all(r['passed'] for r in records+low+neg) else 1
if __name__=='__main__': sys.exit(main())
