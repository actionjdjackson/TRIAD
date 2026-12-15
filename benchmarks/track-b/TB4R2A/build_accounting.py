#!/usr/bin/env python3
"""Generate exact, amended source attributions; do not rewrite any source."""
import argparse, hashlib, json
from pathlib import Path

VERSION='TB4R2A-v1.1-engineering-candidate'
LANGS=('triad','cpp','rust','swift','julia','python')
CONTRACTS=('B01','B02','B03')
SINGLE=('task','typed','runtime','runtime_conservative')
SHARED=('typed_shared','runtime_shared','runtime_conservative_shared','physical_shared')

def sha(p): return hashlib.sha256(p.read_bytes()).hexdigest()
def require(ok,msg):
    if not ok: raise ValueError(msg)
def merge(*parts):
    out={}
    for part in parts:
        for p,ns in part.items(): out.setdefault(p,set()).update(ns)
    return {p:sorted(ns) for p,ns in sorted(out.items())}

def build(root):
    root=Path(root)
    old=json.loads((root/'TB4/accounting-manifest.json').read_text())
    require(old['version']=='TB4-v1.0-candidate','Historical manifest version drift')
    files=dict(old['files'])
    for p,h in files.items(): require(sha(root/p)==h,'Historical source drift: '+p)
    ix={(r['language'],r['configuration'],r['contract']):r['files'] for r in old['rows']}
    rows=[]
    def lines(p): return (root/p).read_text(encoding='utf8').splitlines(True)
    def pick(p,a=1,b=None):
        ls=lines(p); b=len(ls) if b is None else b
        require(1<=a<=b<=len(ls),'Invalid source interval '+p)
        require(p in files and sha(root/p)==files[p],'Unpinned source '+p)
        return {p:list(range(a,b+1))}
    def add(l,k,c,p): rows.append(dict(language=l,configuration=k,contract=c,files=merge(p)))
    host='TB3A/triad-host/RuntimeBoundary.cs'; program='TB3A/triad-host/Program.cs'
    t='TB3A/triad-host/templates/'
    modes={'B01':['B01-add'],'B02':['B02-select','B02-trace'],'B03':['B03-std','B03-Consensus','B03-scope']}
    body_len={'B01-add':3,'B02-select':3,'B02-trace':6,'B03-std':24,'B03-Consensus':24,'B03-scope':24}
    mode_lines={'B01':{13},'B02':{14,15},'B03':{16,17,18}}
    paths={m:t+m+'.triad' for ms in modes.values() for m in ms}
    for c,ms in modes.items():
        ref=lines('TB2/implementations/triad/'+c+'.triad')
        for m in ms:
            if m!='B02-trace': require(ref==lines(paths[m])[:body_len[m]],'Runtime body differs from original reference '+m)
    # Deduplicate identical B03 definition bodies by exact source equality, not heuristic.
    require(all(lines(paths[m])[:24]==lines(paths['B03-std'])[:24] for m in modes['B03']),'B03 duplicate body drift')
    extra={'cpp':{'B01':list(range(12,18)),'B03':[11,*range(18,29)]},
           'rust':{'B01':list(range(6,14)),'B03':list(range(14,26))},
           'swift':{'B01':list(range(3,10)),'B03':[2,*range(10,22)]}}
    for l in LANGS:
        typed=[]; runtime=[]; conservative=[]
        for c in CONTRACTS:
            if l=='triad':
                ms=modes[c]; canonical=ms if c!='B03' else ms[:1]
                task=merge(*(pick(paths[m],1,body_len[m]) for m in canonical))
                typ=task
                # Count actual typed placeholder and call glue once per verified mode.
                glue=merge(*(pick(paths[m],body_len[m]+2) for m in ms))
                # Preserve full checked binding, structural/slot checks, and graph validation.
                projected={host:sorted(set(pick(host)[host])-(set(range(13,19))-mode_lines[c]))}
                guards={program:[6,20,21,37]}
                # Wire-classification filter excluded symmetrically with other adapters.
                run=merge(typ,glue,projected,guards)
                # Deliberately conservative sensitivity additionally counts all bridge arms
                # and the historical narrow diagnostic filter; not a symmetric endpoint.
                cons=merge(typ,glue,pick(host),guards,{program:[32]})
            else:
                task=ix[l,'task',c]; typ=ix[l,'typed',c]; run=ix[l,'runtime',c]
                if c in extra.get(l,{}):
                    require(len(run)==1,'Unexpected multi-file comparator projection')
                    p=next(iter(run)); run=merge(run,{p:extra[l][c]})
                cons=run
            for k,p in [('task',task),('typed',typ),('runtime',run),('runtime_conservative',cons)]: add(l,k,c,p)
            typed.append(typ); runtime.append(run); conservative.append(cons)
        for k,parts in [('typed_shared',typed),('runtime_shared',runtime),('runtime_conservative_shared',conservative)]: add(l,k,'ALL',merge(*parts))
        if l=='triad': physical=merge(pick(host),pick(program),*(pick(p) for p in paths.values()))
        else:
            ps=sorted(p for p in files if p.startswith('TB3B/implementations/'+l+'/'))
            require(len(ps)==2,'Unexpected comparator physical source inventory '+l)
            physical=merge(*(pick(p) for p in ps))
            contractfile=next(p for p in ps if Path(p).name.startswith('contracts.'))
            require({i for i,s in enumerate(lines(contractfile),1) if s.strip()}<=set(merge(*runtime)[contractfile]),'Missing comparator semantic line '+l)
        add(l,'physical_shared','ALL',physical)
    return dict(version=VERSION,languages=list(LANGS),contracts=list(CONTRACTS),views=['full','no_imports'],files=files,rows=rows,
                primary='runtime/full/non_whitespace_characters; contract-balanced geometric mean; revised engineering attribution only',
                historical_primary='TB4-v1.0-candidate unchanged',
                note='Exact source-attribution projections, not independently compiled standalone submissions. Physical shared includes transport and duplicated template definitions. Post-outcome amendment; publication not approved.')

def main():
    a=argparse.ArgumentParser(description=__doc__);a.add_argument('--repo',type=Path,default=Path.cwd());a.add_argument('--out',type=Path,required=True);p=a.parse_args()
    with p.out.open('x',encoding='utf8') as f: json.dump(build(p.repo/'benchmarks/track-b'),f,indent=2,ensure_ascii=False);f.write('\n')
if __name__=='__main__': main()
