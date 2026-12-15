#!/usr/bin/env python3
"""TB4R1 read-only sensitivity audit. No new performance or runtime measurements."""
import argparse, hashlib, json, math, subprocess, sys
from pathlib import Path

def sha(p): return hashlib.sha256(p.read_bytes()).hexdigest()
def read(p): return json.loads(p.read_text(encoding='utf8'))
def require(x,msg):
    if not x: raise ValueError(msg)
def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--repo',type=Path,default=Path.cwd())
    ap.add_argument('--out',type=Path,required=True)
    a=ap.parse_args(); repo=a.repo.resolve(); r=repo/'benchmarks/track-b'; out=a.out.resolve()
    require(not out.exists(),'Output exists; choose a fresh filename')
    v=r/'TB4/verify_tb4_portable.py'
    require(v.is_file(),'Install the previously supplied portable TB4 verifier in TB4/ first')
    subprocess.run([sys.executable,'-B',str(v),'--repo',str(repo)],check=True)
    m=read(r/'TB4/accounting-manifest.json'); archive=r/'results/tb4-full-r1'; metrics=read(archive/'source-metrics.json')
    ix={(x['language'],x['configuration'],x['contract']):x['files'] for x in m['rows']}
    mi={(x['language'],x['configuration'],x['contract'],x['view']):x for x in metrics}
    C=m['contracts']; L=m['languages']; require(C==['B01','B02','B03'],'Unexpected contracts')
    require(L==['triad','cpp','rust','swift','julia','python'],'Unexpected languages')
    for p,h in m['files'].items(): require(sha(r/p)==h,'Source hash drift: '+p)
    field='non_whitespace_characters'
    def n(parts):
        total=0
        for p,ns in parts.items():
            lines=(r/p).read_text(encoding='utf8').splitlines(True)
            require(all(1<=i<=len(lines) for i in ns),'Bad source selection')
            total+=len(''.join(''.join(lines[i-1] for i in sorted(ns)).split()))
        return total
    adds={'cpp':{'B01':range(12,18),'B03':[11,*range(18,29)]},'rust':{'B01':range(6,14),'B03':range(14,26)},'swift':{'B01':range(3,10),'B03':[2,*range(10,22)]}}
    host='TB3A/triad-host/RuntimeBoundary.cs'; trace='TB3A/triad-host/templates/B02-trace.triad'
    modes={'B01':{13},'B02':{14,15},'B03':{16,17,18}}
    scenarios={name:{} for name in ('frozen','trace_replacement','both_b02_bodies','both_plus_type_dependencies','both_plus_dependencies_and_host_mode_projection')}
    selections={name:{} for name in scenarios}
    def add(name,l,c,p):
        scenarios[name].setdefault(l,{})[c]=n(p)
        selections[name].setdefault(l,{})[c]={f:sorted(ns) for f,ns in p.items()}
    for l in L:
        for c in C:
            p={f:set(ns) for f,ns in ix[l,'runtime',c].items()}
            add('frozen',l,c,p)
            require(n(p)==mi[l,'runtime',c,'full'][field],'Archived integer drift')
            q={f:set(ns) for f,ns in (ix[l,'trace_runtime','B02'] if c=='B02' else ix[l,'runtime',c]).items()}
            add('trace_replacement',l,c,q)
            if l=='triad' and c=='B02': p[trace]=set(range(1,7))
            add('both_b02_bodies',l,c,p)
            if l in adds and c in adds[l]: p[next(iter(p))].update(adds[l][c])
            add('both_plus_type_dependencies',l,c,p)
            if l=='triad': p[host]-=set(range(13,19))-modes[c]
            add('both_plus_dependencies_and_host_mode_projection',l,c,p)
    def gm(v): return math.exp(math.fsum(math.log(x) for x in v)/len(v))
    ratios={s:{l:gm([d['triad'][c]/d[l][c] for c in C]) for l in L[1:]} for s,d in scenarios.items()}
    shared={}
    for l in L:
        parts={}
        for c in C:
            for f,ns in selections['both_b02_bodies'][l][c].items(): parts.setdefault(f,set()).update(ns)
        shared[l]=n(parts)
    typed={l:mi[l,'typed_shared','ALL','full'][field] for l in L}; typed['triad']+=n({trace:set(range(1,7))})
    full_sources={l:sum(n({str(p.relative_to(r)):set(range(1,len(p.read_text(encoding='utf8').splitlines())+1))}) for p in (r/'TB3B/implementations'/l).iterdir() if p.is_file()) for l in L[1:]}
    paths=list((r/'TB3A/triad-host').glob('*.cs'))+list((r/'TB3A/triad-host/templates').glob('*.triad'))
    full_sources['triad']=sum(len(''.join(p.read_text(encoding='utf8').split())) for p in paths)
    result=dict(study='TB4R1-review-only',metric=field,view='full',input_hashes={str(p.relative_to(r)):sha(p) for p in [r/'TB4/accounting-manifest.json',r/'TB4/tb4-lock.json',archive/'result-lock.json',archive/'source-metrics.json',archive/'comparisons.json']},counts=scenarios,ratios=ratios,source_selections=selections,shared_runtime_both_bodies=shared,shared_typed_both_bodies=typed,physical_execution_source_including_transport_and_duplicate_templates=full_sources,limitations='Descriptive projections, not newly compiled standalone implementations. No token recomputation. Original endpoint unchanged. Publication not approved.')
    out.parent.mkdir(parents=True,exist_ok=True)
    with out.open('x',encoding='utf8') as f: json.dump(result,f,indent=2,allow_nan=False); f.write('\n')
    print('Review-only sensitivities (TRIAD/comparator):')
    for l in L[1:]: print(l,*(f'{ratios[s][l]:.6f}' for s in scenarios))
    print('Saved',out)
if __name__=='__main__': main()
