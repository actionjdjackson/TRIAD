#!/usr/bin/env python3
"""Verify the historical baseline and measure the separately locked amended attribution."""
import argparse, csv, importlib.util, json, subprocess, sys
from decimal import Decimal, localcontext
from pathlib import Path
sys.dont_write_bytecode=True
from build_accounting import VERSION, LANGS, CONTRACTS, SINGLE, SHARED, build, require, sha
HERE=Path(__file__).resolve().parent
ROOT=HERE.parent
REPO=ROOT.parent.parent
FIELDS=('lines','characters','non_whitespace_characters','tokens')

def read(p): return json.loads(p.read_text(encoding='utf8'))
def save(p,x):
    with p.open('x',encoding='utf8') as f: json.dump(x,f,indent=2,ensure_ascii=False,allow_nan=False);f.write('\n')
def old_module():
    spec=importlib.util.spec_from_file_location('tb4_r2a_frozen',ROOT/'TB4/run_tb4.py')
    mod=importlib.util.module_from_spec(spec);spec.loader.exec_module(mod);return mod

def inputs():
    lock=read(HERE/'tb4r2a-lock.json');require(lock['version']==VERSION,'Amendment version drift')
    require(set(lock['package'])=={p.name for p in HERE.iterdir() if p.is_file() and p.name!='tb4r2a-lock.json'},'Amendment package inventory drift')
    for p,h in lock['package'].items(): require(sha(HERE/p)==h,'Amendment package drift: '+p)
    for p,h in lock['prior'].items(): require(sha(ROOT/p)==h,'Historical evidence drift: '+p)
    subprocess.run([sys.executable,'-B',str(ROOT/'TB4/verify_tb4_portable.py'),'--repo',str(REPO)],check=True)
    m=read(HERE/'accounting-manifest.json');require(m==build(ROOT),'Regenerated amended manifest differs from locked selections')
    old=old_module();items=list(old.selections(m))
    expected={f'{l}/{k}/{c}/{v}' for l in LANGS for k in (*SINGLE,*SHARED) for c in (CONTRACTS if k in SINGLE else ('ALL',)) for v in m['views']}
    require(len(items)==len(expected) and {k for k,_ in items}==expected,'Amendment measurement inventory drift')
    static=read(ROOT/'results/tb4-full-r1/static-review.json')
    print(f'{VERSION}: {len(items)} frozen source/view rows; historical evidence accepted.',flush=True)
    return old,items,static

def summary(rows):
    ix={(r['language'],r['configuration'],r['contract'],r['view']):r for r in rows}
    result=[]
    with localcontext() as ctx:
        ctx.prec=50
        def gm(rs): return float((sum(x.ln() for x in rs)/Decimal(len(rs))).exp())
        for k in (*SINGLE,*SHARED):
            cs=CONTRACTS if k in SINGLE else ('ALL',)
            for v in ('full','no_imports'):
                for field in FIELDS:
                    a=[ix['triad',k,c,v][field] for c in cs]
                    if a[0] is None: continue
                    for l in LANGS[1:]:
                        b=[ix[l,k,c,v][field] for c in cs];require(all(type(n)==int and n>0 for n in a+b),'Invalid measurement denominator')
                        rs=[Decimal(x)/Decimal(y) for x,y in zip(a,b)]
                        loo=[gm([x for j,x in enumerate(rs) if j!=i]) for i in range(len(rs))] if len(rs)>1 else []
                        result.append(dict(configuration=k,view=v,metric=field,comparator=l,contracts=list(cs),triad_total=sum(a),comparator_total=sum(b),ratios=dict(zip(cs,map(float,rs))),geomean=gm(rs),aggregate_ratio=float(Decimal(sum(a))/Decimal(sum(b))),leave_one_out_min=min(loo) if loo else None,leave_one_out_max=max(loo) if loo else None))
    return result

def verify(out,old,items,static):
    lock=read(out/'result-lock.json');require(lock['input_lock']==sha(HERE/'tb4r2a-lock.json'),'Wrong amendment input lock')
    env=read(out/'environment.json');require(env['study']==VERSION and env['accounting_sha256']==sha(HERE/'accounting-manifest.json'),'Amendment identity drift')
    require(env['token_status'] in ('complete','not_measured'),'Invalid token status')
    required={'environment.json','source-metrics.json','source-metrics.csv','comparisons.json','static-review.json'}
    if env['token_status']=='complete': required.add('token-evidence.json')
    require(set(lock['files'])==required and {p.name for p in out.iterdir()}==required|{'result-lock.json'},'Amendment result inventory drift')
    for p,h in lock['files'].items(): require(sha(out/p)==h,'Amendment result drift: '+p)
    tok=read(out/'token-evidence.json') if env['token_status']=='complete' else None
    if tok is not None:
        require(set(tok['toolchains'])==set(LANGS)|{'csharp'} and tok['adapter_hashes'],'Missing frontend metadata')
    rows=old.compute(items,tok['counts'] if tok else None)
    require(rows==read(out/'source-metrics.json'),'Amended measurement drift')
    require(summary(rows)==read(out/'comparisons.json'),'Amended ratio drift')
    require(static==read(out/'static-review.json'),'Static evidence drift')
    with (out/'source-metrics.csv').open(encoding='utf8',newline='') as f:
        require(list(csv.DictReader(f))==[{k:('' if r[k] is None else str(r[k])) for k in ['language','configuration','contract','view',*FIELDS]} for r in rows],'CSV drift')
    print(f'Amended archive verified: {len(rows)} rows; tokens {env["token_status"]}; no publication approval.',flush=True)
    return rows

def main():
    ap=argparse.ArgumentParser(description=__doc__);g=ap.add_mutually_exclusive_group(required=True);g.add_argument('--oracle-only',action='store_true');g.add_argument('--out',type=Path);g.add_argument('--verify-run',type=Path);ap.add_argument('--tokens',action='store_true');a=ap.parse_args()
    require(not a.tokens or a.out is not None,'--tokens requires --out')
    old,items,static=inputs()
    if a.oracle_only:return
    if a.verify_run:verify(a.verify_run.resolve(),old,items,static);return
    out=a.out.resolve();out.mkdir(parents=True,exist_ok=False)
    tok=old.get_tokens(items,out) if a.tokens else None
    if tok: save(out/'token-evidence.json',tok)
    rows=old.compute(items,tok['counts'] if tok else None);comp=summary(rows)
    save(out/'source-metrics.json',rows);old.csvout(out/'source-metrics.csv',rows);save(out/'comparisons.json',comp);save(out/'static-review.json',static)
    save(out/'environment.json',dict(study=VERSION,accounting_sha256=sha(HERE/'accounting-manifest.json'),python=sys.version,token_status='complete' if tok else 'not_measured',publication='Internal engineering candidate; no publication approval',evidence='Historical archived runs verified, not reexecuted',statistics='50-digit Decimal log/exp'))
    save(out/'result-lock.json',dict(input_lock=sha(HERE/'tb4r2a-lock.json'),files={p.name:sha(p) for p in sorted(out.iterdir()) if p.is_file()}))
    verify(out,old,items,static)
    for r in comp:
        if (r['configuration'],r['view'],r['metric'])==('runtime','full','non_whitespace_characters'):
            print(r['comparator'],f"amended attribution ratio={r['geomean']:.6f}")
if __name__=='__main__':
    try:main()
    except (ValueError,OSError,KeyError,RuntimeError,subprocess.SubprocessError) as e:sys.exit('TB4R2A: '+str(e))
