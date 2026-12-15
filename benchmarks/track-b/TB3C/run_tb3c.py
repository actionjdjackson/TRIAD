#!/usr/bin/env python3
"""Run deliberately defective executable variants against frozen TB3A semantics."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import importlib.util
import json
import os
from pathlib import Path
import shutil
import sys
import tempfile

sys.dont_write_bytecode=True
from mutations import NAMES, comparator, triad
HERE=Path(__file__).resolve().parent
ROOT=HERE.parent
REPO=ROOT.parents[1]
LANGS=('triad','cpp','rust','swift','julia','python')

def load(name,path):
    spec=importlib.util.spec_from_file_location(name,path)
    mod=importlib.util.module_from_spec(spec); spec.loader.exec_module(mod); return mod
A=load('frozen_tb3a',ROOT/'TB3A/run_tb3a.py')
B=load('frozen_tb3b',ROOT/'TB3B/run_tb3b.py')
read,sha,save,require=A.read,A.sha,A.save,A.require

def source_map(lang):
    if lang=='triad':
        d=ROOT/'TB3A/triad-host'
        return {str(p.relative_to(d)):p for p in [d/'Program.cs',d/'RuntimeBoundary.cs',d/'Tb3aHost.csproj',*sorted((d/'templates').glob('*.triad'))]}
    return {p.name:p for p in B.sources(lang)}

def variant(lang,nc):
    result={}
    for rel,p in source_map(lang).items():
        s=p.read_text(encoding='utf8')
        if lang=='triad': s=triad(nc,p.name,s)
        elif p.name==B.FILES[lang][0]: s=comparator(lang,nc,s)
        result[rel]=s
    require(any(v!=source_map(lang)[k].read_text(encoding='utf8') for k,v in result.items()),'No mutation applied')
    return result

def selection(probes,nc):
    def key(p): return (p['contract'],p['mode'],*p['arguments'])
    controls={('B01','add',1,1),('B02','select',0,0),('B03','std',0,1)}
    arithmetic={('B01','add',-4,4),('B01','add',-4,0),('B01','add',4,0)}
    select_edges={('B02','select',0,-4),('B02','select',0,4),('B02','select',-1,4),('B02','select',1,-4)}
    def chosen(p):
        c,m,a,b=key(p); st=p['expected']['status']
        if key(p) in controls: return True
        if nc in ('NC01','NC02'): return c=='B01' and (st=='overflow' or key(p) in arithmetic)
        if nc=='NC03': return st=='reject-input'
        if nc in ('NC04','NC05'): return (c=='B02' and m=='trace') or key(p) in select_edges
        if nc=='NC06': return c=='B03' and m=='Consensus' and st!='reject-input'
        if nc=='NC07': return c=='B03' and m=='scope'
        return False
    return [p for p in probes if chosen(p)]

def outcome(status,value=None,trace=()):
    return dict(status=status,stage='construction' if status=='reject-input' else 'execution',value=value,trace=list(trace))

def predicted(nc,p,lookup):
    c,m=p['contract'],p['mode']; a,b=p['arguments']; e=p['expected']
    if nc in ('NC01','NC02') and c=='B01':
        n=a+b; return outcome('ok',(n+4)%9-4 if nc=='NC01' else min(4,max(-4,n)))
    if nc=='NC03' and e['status']=='reject-input':
        x,y={'B01':(4,4),'B02':(1,4),'B03':(1,1)}[c]
        return lookup[(c,m,min(x,max(-x,a)),min(y,max(-y,b)))]['expected']
    if nc=='NC04' and c=='B02':
        marks=[]
        for i,label in [(-1,'negative'),(0,'zero'),(1,'positive')]:
            if m=='trace': marks.append(label)
            if i and abs(b+i)>4: return outcome('overflow',trace=marks)
        return outcome('ok',a+b if a else 0,marks)
    if nc=='NC05' and c=='B02' and m=='trace' and e['status']=='ok':
        return outcome('ok',e['value'],e['trace']*2)
    if nc=='NC06' and c=='B03' and m=='Consensus': return outcome('ok',min(a,b))
    if nc=='NC07' and c=='B03' and m=='scope': return outcome('ok',trace=[*e['trace'][:-1],str(a if a==b else 0)])
    return e

def make_plan(probes):
    lookup={(p['contract'],p['mode'],*p['arguments']):p for p in probes}
    return {'version':'TB-3C-v1.0','manifest_sha256':sha(A.MANIFEST),'controls':{
        nc:{'description':name,'cases':[{'id':p['id'],'mutant_expected':predicted(nc,p,lookup),
            'must_fail_frozen':predicted(nc,p,lookup)!=p['expected']} for p in selection(probes,nc)]}
        for nc,name in NAMES.items()}}

def verify_inputs():
    lock=read(HERE/'tb3c-lock.json')
    require(lock['version']=='TB-3C-v1.0','Wrong TB3C lock')
    for rel,h in lock['files'].items(): require(sha(HERE/rel)==h,'TB3C package drift: '+rel)
    for rel,h in lock['parent_files'].items(): require(sha(ROOT/rel)==h,'Parent evidence drift: '+rel)
    probes=A.verify_inputs()
    require(read(HERE/'mutation-plan.json')==make_plan(probes),'Mutation plan drift')
    for lang in LANGS:
        folder=ROOT/'results'/('tb3a-triad-r1' if lang=='triad' else 'tb3b-r1/'+lang)
        require(A.verify_run(folder,probes)==0,'Baseline did not pass: '+lang)
        env=read(folder/'environment.json')
        require(env['adapter']==lang,'Baseline adapter identity mismatch')
        # Archived paths are machine-specific; compare the complete hash inventory.
        expected=list(env['sources'].values())
        actual=[sha(p) for p in source_map(lang).values()]
        if lang=='triad': actual += [sha(p) for p in sorted((ROOT/'TB2/implementations/triad').glob('*.triad'))]
        require(sorted(expected)==sorted(actual),'Archived baseline source hashes differ: '+lang)
    for lang in LANGS:
        for nc in NAMES: variant(lang,nc)
    return probes,read(HERE/'mutation-plan.json')['controls']

def record_case(p,expect,prefix,lang):
    row=A.run_case(p,prefix,lang)
    return dict(**row,mutant_expected=expect['mutant_expected'],must_fail_frozen=expect['must_fail_frozen'],
                control_passed=judge(row,expect,lang))

def judge(row,expect,lang):
    # A crashed adapter, malformed JSON or generic exception is not a killed mutant.
    try: observed=A.normalize(row['raw'])
    except (ValueError,TypeError,KeyError): return False
    predicted=expect['mutant_expected']
    if {k:observed[k] for k in predicted}!=predicted: return False
    _,passed,_=A.evaluate(row['probe'],row['raw'],lang)
    return passed is not expect['must_fail_frozen']

def build_plan(lang,exe,tmp):
    if lang=='triad':
        return [exe,'build',tmp/'Tb3aHost.csproj','-c','Release'],[exe,tmp/'bin/Release/net10.0/Tb3aHost.dll',tmp/'templates']
    a,b=[tmp/name for name in B.FILES[lang]]; binary=tmp/'adapter'
    if lang=='cpp': return [exe,'-std=c++20','-O0','-Wall','-Wextra','-pedantic',b,'-o',binary],[binary]
    if lang=='rust': return [exe,'--edition=2021','-C','overflow-checks=yes','-C','opt-level=0',b,'-o',binary],[binary]
    if lang=='swift': return [exe,'-swift-version','6','-Onone',a,b,'-o',binary],[binary]
    if lang=='julia': return None,[exe,*B.JULIA_FLAGS,b]
    return None,[exe,'-B',b]

def config_summary(rows):
    return dict(status='detected' if all(r['control_passed'] for r in rows) and any(r['must_fail_frozen'] for r in rows) else 'failed',
                probes=len(rows),matched=sum(r['control_passed'] for r in rows),
                predicted_mismatches=sum(r['must_fail_frozen'] for r in rows),
                observed_mismatches=sum(not r['passed'] for r in rows),
                confirmed_mismatches=sum(r['must_fail_frozen'] and r['control_passed'] for r in rows))

def one(lang,nc,out,probes,plan,jobs):
    folder=out/lang/nc; folder.mkdir(parents=True)
    texts=variant(lang,nc)
    for rel,s in texts.items():
        p=folder/'sources'/rel; p.parent.mkdir(parents=True,exist_ok=True); p.write_text(s,encoding='utf8')
    meta=dict(language=lang,mutation=nc,original_sources={k:sha(p) for k,p in source_map(lang).items()},
              mutant_sources={k:sha(folder/'sources'/k) for k in texts},status='blocked')
    exe=shutil.which(os.environ.get('DOTNET','dotnet')) if lang=='triad' else B.tool(lang)
    if not exe:
        meta['reason']='toolchain missing';save(folder/'build.json',meta)
        return dict(status='blocked',reason=meta['reason'])
    meta['version']=B.run([exe,'-Vv' if lang=='rust' else '--version'])
    if meta['version']['exit']!=0:
        meta['reason']='version check failed';save(folder/'build.json',meta);return dict(status='blocked',reason=meta['reason'])
    # The TRIAD project has relative references four levels above its directory.
    # A temporary sibling-depth directory under TB3C preserves that layout.
    with tempfile.TemporaryDirectory(prefix='.mutant-',dir=HERE if lang=='triad' else None) as temp:
        tmp=Path(temp)
        for rel in texts:
            p=tmp/rel;p.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(folder/'sources'/rel,p)
        build,prefix=build_plan(lang,exe,tmp); prefix=list(map(str,prefix))
        meta['build']=B.run(build,timeout=600) if build else None
        if build and meta['build']['exit']!=0:
            meta['reason']='build failed';save(folder/'build.json',meta);return dict(status='blocked',reason=meta['reason'])
        meta['artifacts']={p.name:sha(p) for p in sorted((tmp/'bin/Release/net10.0').glob('*.dll'))} if lang=='triad' else ({'adapter':sha(tmp/'adapter')} if build else {})
        meta.update(status='ready',command_prefix=prefix);save(folder/'build.json',meta)
        with ThreadPoolExecutor(jobs) as pool:
            rows=list(pool.map(lambda e: record_case(probes[e['id']],e,prefix,lang),plan['cases']))
        save(folder/'verification.json',rows); report=config_summary(rows);save(folder/'summary.json',report)
        for r in rows:
            if not r['control_passed']: print('UNEXPECTED',lang,nc,r['probe']['id'],repr(r['raw'])[:400],flush=True)
        return report

def verify_run(out,probes,plans):
    report=read(out/'summary.json'); env=read(out/'environment.json')
    require(env['plan_sha256']==sha(HERE/'mutation-plan.json') and env['lock_sha256']==sha(HERE/'tb3c-lock.json'),'Run identity drift')
    results={}
    require(env['languages'] and len(set(env['languages']))==len(env['languages']) and set(env['languages'])<=set(LANGS),'Invalid language inventory')
    require(env['mutations'] and len(set(env['mutations']))==len(env['mutations']) and set(env['mutations'])<=set(NAMES),'Invalid mutant inventory')
    for lang in env['languages']:
        for nc in env['mutations']:
            folder=out/lang/nc;meta=read(folder/'build.json');texts=variant(lang,nc)
            require((meta['language'],meta['mutation'])==(lang,nc),'Build identity drift')
            require(meta['original_sources']=={k:sha(p) for k,p in source_map(lang).items()},'Original source drift')
            require({str(p.relative_to(folder/'sources')) for p in (folder/'sources').rglob('*') if p.is_file()}==set(texts),'Mutant source inventory drift')
            require(meta['mutant_sources']=={k:sha(folder/'sources'/k) for k in texts} and all((folder/'sources'/k).read_text(encoding='utf8')==v for k,v in texts.items()),'Mutant source drift')
            if meta['status']=='blocked':
                result=dict(status='blocked',reason=meta['reason'])
            else:
                require(meta['status']=='ready','Invalid build state')
                rows=read(folder/'verification.json');cases=plans[nc]['cases'];require(len(rows)==len(cases),'Coverage drift')
                for r,e in zip(rows,cases):
                    p=probes[e['id']];require(r['probe']==p,'Probe drift')
                    require(r['command']==[*meta['command_prefix'],p['contract'],p['mode'],*map(str,p['arguments'])],'Command drift')
                    require(r['mutant_expected']==e['mutant_expected'] and r['must_fail_frozen']==e['must_fail_frozen'],'Prediction drift')
                    normalized,passed,reason=A.evaluate(p,r['raw'],lang)
                    require((normalized,passed,reason)==(r['normalized'],r['passed'],r['reason']),'Frozen verdict drift')
                    require(r['control_passed']==judge(r,e,lang),'Mutant verdict drift')
                result=config_summary(rows);require(result==read(folder/'summary.json'),'Configuration summary drift')
            results[f'{lang}/{nc}']=result
    require(report==overall(results),'Overall summary drift')
    print('Archived TB3C evidence verified (not re-executed):',report['detected'],'/',report['configurations'],flush=True)
    return int(report['detected']!=report['configurations'])

def overall(results):
    return dict(study='TB-3C',configurations=len(results),detected=sum(r['status']=='detected' for r in results.values()),
                failed=sum(r['status']=='failed' for r in results.values()),blocked=sum(r['status']=='blocked' for r in results.values()),
                probes=sum(r.get('probes',0) for r in results.values()),matched=sum(r.get('matched',0) for r in results.values()),
                confirmed_mismatches=sum(r.get('confirmed_mismatches',0) for r in results.values()),results=results,
                publication_gate='TB4 source accounting and static capability review; no rankings')

def main():
    ap=argparse.ArgumentParser(description=__doc__);g=ap.add_mutually_exclusive_group(required=True)
    g.add_argument('--oracle-only',action='store_true');g.add_argument('--out',type=Path);g.add_argument('--verify-run',type=Path)
    ap.add_argument('--languages',nargs='+',choices=LANGS,default=list(LANGS));ap.add_argument('--mutations',nargs='+',choices=list(NAMES),default=list(NAMES));ap.add_argument('--jobs',type=int,default=1)
    args=ap.parse_args();require(1<=args.jobs<=8 and len(set(args.languages))==len(args.languages) and len(set(args.mutations))==len(args.mutations),'Invalid jobs or duplicate selection')
    probes,plan=verify_inputs(); by_id={p['id']:p for p in probes}
    for nc,c in plan.items(): print(nc,len(c['cases']),'probes;',sum(e['must_fail_frozen'] for e in c['cases']),'predicted mismatches',flush=True)
    if args.oracle_only:return 0
    if args.verify_run:return verify_run(args.verify_run.resolve(),by_id,plan)
    out=args.out.resolve();out.mkdir(parents=True,exist_ok=False)
    save(out/'environment.json',dict(plan_sha256=sha(HERE/'mutation-plan.json'),lock_sha256=sha(HERE/'tb3c-lock.json'),languages=args.languages,mutations=args.mutations,jobs=args.jobs,commit=B.run(['git','rev-parse','HEAD']),status=B.run(['git','status','--porcelain'])))
    results={}
    for lang in args.languages:
        for nc in args.mutations:
            r=one(lang,nc,out,by_id,plan[nc],args.jobs);results[f'{lang}/{nc}']=r;print(lang,nc,r,flush=True)
    report=overall(results);save(out/'summary.json',report)
    print(json.dumps({k:v for k,v in report.items() if k!='results'},indent=2),flush=True)
    return verify_run(out,by_id,plan)

if __name__=='__main__':
    try: sys.exit(main())
    except (ValueError,OSError,TypeError,KeyError) as e: sys.exit('TB3C: '+str(e))
