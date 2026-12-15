#!/usr/bin/env python3
"""TB-2 reference pilot: no measurement or comparator ranking."""
import argparse, collections, hashlib, itertools, json, platform, re, subprocess, sys
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
HERE=Path(__file__).resolve().parent
REPO=HERE.parents[2] # benchmarks/track-b/TB2
CLI=REPO/'src/TRIAD.Cli/bin/Release/net10.0/triad.dll'
IMPL=HERE/'implementations/triad'

def sha(p): return hashlib.sha256(p.read_bytes()).hexdigest()
def save(p,v): p.write_text(json.dumps(v,indent=2,ensure_ascii=False)+'\n',encoding='utf8')
def require(ok,msg):
    if not ok: raise ValueError(msg)
def command(cmd, timeout=60):
    p=subprocess.run([str(x) for x in cmd],cwd=REPO,capture_output=True,text=True,encoding='utf8',timeout=timeout)
    return dict(exit=p.returncode,stdout=p.stdout,stderr=p.stderr)
def checked(n): return {'status':'ok','value':n} if -4<=n<=4 else {'status':'overflow'}
def oracle():
    rows=[]
    for a,b in itertools.product(range(-4,5),repeat=2): rows.append(dict(contract='B01',inputs=dict(a=a,b=b),expected=checked(a+b)))
    for s,x in itertools.product(range(-1,2),range(-4,5)): rows.append(dict(contract='B02',inputs=dict(selector=s,start=x),expected=checked(0 if s==0 else x+s)))
    for mode in ('std','Consensus'):
        for a,b in itertools.product(range(-1,2),repeat=2): rows.append(dict(contract='B03',inputs=dict(mode=mode,a=a,b=b),expected=dict(status='ok',value=min(a,b) if mode=='std' else a if a==b else 0)))
    return rows

def verify_oracle(path):
    vectors=json.loads(path.read_text())['vectors']
    key=lambda r:json.dumps(r,sort_keys=True)
    require(collections.Counter(map(key,vectors))==collections.Counter(map(key,oracle())), 'Pilot oracle mismatch')
    return vectors

def mainfn(typ,body): return f'\nfunc main() -> {typ} {{\n{body}\n}}\n'
def cases(vectors):
    texts={c:(IMPL/(c+'.triad')).read_text() for c in ('B01','B02','B03')}
    def add(id,c,source,status,value=None,typ=None,trace='',kind='core',error=None):
        return dict(id=id,contract=c,kind=kind,source=source,status=status,value=value,type=typ,trace=trace,error=error)
    for i,v in enumerate(vectors):
        c,x,e=v['contract'],v['inputs'],v['expected']
        if c=='B01': call=f'checkedAdd({x["a"]}, {x["b"]})'; typ='ti<2>'; n=x['a']+x['b']
        elif c=='B02': call=f'choose({x["selector"]}, {x["start"]})'; typ='ti<2>'; n=x['start']+x['selector']
        else: call=f'{"ordered" if x["mode"]=="std" else "agreement"}({x["a"]}, {x["b"]})'; typ='trit'; n=None
        yield dict(add(f'core-{i+1:03}',c,texts[c]+mainfn(typ,'    return '+call+';'),e['status'],e.get('value'),typ,error=f'Value {n} does not fit ti<2>.' if e['status']=='overflow' else None), inputs=x)
    # Instrument the same selection expression, not a replacement dispatch algorithm.
    original='return s : start - 1 : 0 : start + 1;'
    require(texts['B02'].count(original)==1,'Trace adapter anchor changed')
    helpers='''func negative(start: ti<2>) -> ti<2> { print("negative"); return start - 1; }
func zero() -> ti<2> { print("zero"); return 0; }
func positive(start: ti<2>) -> ti<2> { print("positive"); return start + 1; }
'''
    traced=helpers+texts['B02'].replace(original,'return s : negative(start) : zero() : positive(start);')
    for s,x in itertools.product(range(-1,2),range(-4,5)):
        n=0 if s==0 else x+s; e=checked(n)
        yield add(f'trace-{s+1}-{x+4}','B02',traced+mainfn('ti<2>',f'    return choose({s}, {x});'),e['status'],e.get('value'),'ti<2>',('negative','zero','positive')[s+1]+'\n','trace',f'Value {n} does not fit ti<2>.' if e['status']=='overflow' else None)
    for a,b in itertools.product(range(-1,2),repeat=2):
        m=min(a,b); k=a if a==b else 0
        yield add(f'scope-{a+1}-{b+1}','B03',texts['B03']+mainfn('void',f'    scoped({a}, {b});'), 'ok',trace=''.join(f'{n}\n' for n in (m,k,m,k,m)),kind='scope')
    # Typed input boundary rejection is a static probe, not runtime input validation.
    invalid=[('B01','ti<2>','checkedAdd(5, 0)'),('B01','ti<2>','checkedAdd(-5, 0)'),('B01','ti<2>','checkedAdd(0, 5)'),('B01','ti<2>','checkedAdd(0, -5)'),('B02','ti<2>','choose(2, 0)'),('B02','ti<2>','choose(-2, 0)'),('B02','ti<2>','choose(0, 5)'),('B02','ti<2>','choose(0, -5)')]
    invalid += [('B03','trit',f'{fn}({a}, {b})') for fn in ('ordered','agreement') for a,b in ((2,0),(-2,0),(0,2),(0,-2))]
    for i,(c,t,expr) in enumerate(invalid): yield add(f'boundary-{i+1:02}',c,texts[c]+mainfn(t,'    return '+expr+';'),'reject',kind='static-boundary')
    nominal=[('B01','ti<2>','let x: trit = 1; return checkedAdd(x, 0);'),('B02','ti<2>','return choose(true, 0);'),('B02','ti<2>','let x: ti<1> = 1; return choose(x, 0);'),('B03','trit','return ordered(true, 0);'),('B03','trit','let x: ti<1> = 1; return agreement(x, 0);')]
    for i,(c,t,body) in enumerate(nominal): yield add(f'nominal-{i+1:02}',c,texts[c]+mainfn(t,body),'reject',kind='static-nominal')

def matches(c,r):
    if c['status']=='reject':
        pattern = r'Literal does not fit (?:ti<2>|trit)\.' if c['kind']=='static-boundary' else r'Expected (?:ti<2>|trit), found (?:trit|bool|ti<1>)'
        return r['exit']==2 and not r['stdout'] and bool(re.search(r'\.triad\(\d+,\d+\):',r['stderr'])) and bool(re.search(pattern,r['stderr']))
    if c['status']=='overflow': return r['exit']==1 and r['stdout']==c['trace'] and r['stderr'].strip()==c['error']
    expected=c['trace']+(f'{c["value"]} : {c["type"]}\n' if c['type'] else '')
    return r['exit']==0 and not r['stderr'] and r['stdout']==expected

def run_case(c,out):
    p=out/'drivers'/(c['id']+'.triad');p.write_text(c['source'],encoding='utf8')
    cmd=['dotnet',str(CLI),'check' if c['status']=='reject' else 'run',str(p)]
    try: r=command(cmd,30)
    except (OSError,subprocess.TimeoutExpired) as e: r=dict(exit=None,stdout='',stderr=str(e))
    return dict(**{k:v for k,v in c.items() if k!='source'},source_sha256=sha(p),command=cmd,observed=r,passed=matches(c,r))

def main():
    ap=argparse.ArgumentParser(description=__doc__);ap.add_argument('--out',type=Path);ap.add_argument('--jobs',type=int,default=2);ap.add_argument('--oracle-only',action='store_true');args=ap.parse_args()
    vectors=verify_oracle(HERE.parent/'track-b-pilot/pilot-vectors.json'); cs=list(cases(vectors)); require(len({c['id'] for c in cs})==len(cs),'duplicate ids')
    print('Oracle verified:',len(vectors),'core vectors;',len(cs),'total probes',flush=True)
    # Matcher negative controls (not yet compiled comparator negative controls).
    sample=next(c for c in cs if c['status']=='overflow');require(not matches(sample,dict(exit=0,stdout='-1 : ti<2>\n',stderr='')),'wrapping accepted')
    sample=next(c for c in cs if c['kind']=='trace' and c['status']=='ok');require(not matches(sample,dict(exit=0,stdout='negative\nzero\npositive\n'+f'{sample["value"]} : ti<2>\n',stderr='')),'eager trace accepted')
    sample=next(c for c in cs if c['kind']=='scope' and c['trace']=='-1\n0\n-1\n0\n-1\n');require(not matches(sample,dict(exit=0,stdout='-1\n'*5,stderr='')),'wrong algebra accepted')
    if args.oracle_only:return 0
    require(args.out is not None and CLI.is_file(),'Supply --out and build TRIAD.Cli Release first');require(1<=args.jobs<=8,'jobs must be 1..8')
    out=args.out.resolve();out.mkdir(parents=True,exist_ok=False);(out/'drivers').mkdir()
    env=dict(commit=command(['git','rev-parse','HEAD']),status=command(['git','status','--porcelain']),dotnet=command(['dotnet','--version']),platform=platform.platform(),python=platform.python_version(),assemblies={p.name:sha(p) for p in sorted(CLI.parent.glob('*.dll'))},inputs={str(p.relative_to(HERE.parent)):sha(p) for p in [HERE/'run_tb2.py',HERE.parent/'track-b-pilot/pilot-vectors.json',HERE.parent/'track-b-pilot/track-b-protocol.md',*sorted(IMPL.glob('*.triad'))]})
    save(out/'environment.json',env)
    with ThreadPoolExecutor(args.jobs) as pool: rows=list(pool.map(lambda c:run_case(c,out),cs))
    save(out/'verification.json',rows)
    counts={k:dict(total=len(rs),passed=sum(r['passed'] for r in rs)) for k in sorted({r['kind'] for r in rows}) for rs in [[r for r in rows if r['kind']==k]]};save(out/'summary.json',counts)
    for k,v in counts.items():print(k,v['passed'],'/',v['total'])
    for r in rows:
        if not r['passed']:print('FAIL',r['id'],repr(r['observed'])[:500])
    return int(not all(r['passed'] for r in rows))
if __name__=='__main__':sys.exit(main())
