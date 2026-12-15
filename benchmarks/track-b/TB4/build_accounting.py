"""Authoring-only source attribution. Freeze before measuring; never alter old files."""
import json
from pathlib import Path
import hashlib
import sys
ROOT=Path(sys.argv[1]).resolve()
OUT=Path(sys.argv[2]).resolve()
C=('B01','B02','B03')
L=('triad','cpp','rust','swift','julia','python')
files={}
rows=[]
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def pick(p,*ranges):
    f=ROOT/p; lines=f.read_text(encoding='utf8').splitlines()
    nums=set()
    for r in ranges:
        a,b=(r,r) if isinstance(r,int) else r
        assert 1<=a<=b<=len(lines),(p,r,len(lines))
        nums.update(range(a,b+1))
    files[p]=sha(f)
    return {p:nums}
def union(*parts):
    out={}
    for part in parts:
        for p,ns in part.items():out.setdefault(p,set()).update(ns)
    return out
def add(lang,config,contract,part):
    rows.append(dict(language=lang,configuration=config,contract=contract,files={p:sorted(ns) for p,ns in sorted(part.items())}))
# TRIAD: reference source and full mandatory bridge; Program contains separate result-type guards and narrow trap filter.
base='TB2/implementations/triad/'
triad={c:pick(base+c+'.triad',(1,len((ROOT/(base+c+'.triad')).read_text().splitlines()))) for c in C}
host=union(pick('TB3A/triad-host/RuntimeBoundary.cs',(1,50)),pick('TB3A/triad-host/Program.cs',6,(20,21),32,37))
trace=pick('TB3A/triad-host/templates/B02-trace.triad',(1,6))
for c in C:
    add('triad','task',c,triad[c]);add('triad','typed',c,triad[c]);add('triad','runtime',c,union(triad[c],host))
add('triad','typed_shared','ALL',union(*triad.values()))
add('triad','runtime_shared','ALL',union(*triad.values(),host))
add('triad','trace_runtime','B02',union(trace,host))
add('triad','trace_runtime_shared','ALL',union(triad['B01'],trace,triad['B03'],host))
# Comparator: task, typed-domain closure, runtime projection. Range lists are exact original physical lines.
# The dispatch projection includes common declarations/signatures, the selected contract arms and structural/fail-closed lines.
# An indivisible shared line (e.g. Inputs enum) is charged in full; no synthetic code or arbitrary allocation.
D={
'cpp':dict(name='contracts.hpp',task=[[(23,27)],[(30,35)],[(36,46)]],
 typed=[[1,4,10,11,(18,28)],[1,3,4,5,(10,35)],[1,2,3,4,5,10,(12,17),29,(36,46)]],
 dispatch=[[3,5,6,7,8,29,(47,49),52,53,54,55,61,62],[6,7,8,29,47,48,50,52,53,54,56,61,62],[6,7,8,47,48,51,52,53,54,(57,62)]]),
'rust':dict(name='contracts.rs',task=[[(21,24)],[(26,33)],[(34,47)]],
 typed=[[(1,4),(14,25)],[(1,33)],[(1,2),(6,13),(34,47)]],
 dispatch=[[(48,51),(54,59),(65,67)],[(48,50),52,(54,58),(60,61),(65,67)],[(3,4),(48,50),53,(54,58),(62,67)]]),
'swift':dict(name='contracts.swift',task=[[(16,20)],[(22,28)],[(29,42)]],
 typed=[[1,2,(10,21)],[(1,28)],[1,(3,9),(29,42)]],
 dispatch=[[(43,46),(49,54),(60,62)],[(43,45),47,(49,53),(55,56),(60,62)],[(43,45),48,(49,53),(57,62)]]),
'julia':dict(name='contracts.jl',task=[[(19,23)],[(24,35)],[(36,51)]],
 typed=[[(1,4),(12,23)],[(1,35)],[(1,3),(5,11),(36,51)]],
 dispatch=[[(52,53),(56,59),(68,69)],[52,54,(56,58),(60,62),67,68,69],[52,55,(56,58),60,(63,69)]]),
'python':dict(name='contracts.py',task=[[(14,17)],[(20,26)],[(29,42)]],
 typed=[[1,2,(9,17)],[(1,26)],[1,(4,7),(29,42)]],
 dispatch=[[(45,46),(49,53),60],[45,47,(49,52),(54,55),60],[45,48,(49,52),(56,60)]])}
for lang,d in D.items():
    path=f'TB3B/implementations/{lang}/{d["name"]}'
    typed=[];runtime=[]
    for i,c in enumerate(C):
        t=pick(path,*d['task'][i]);s=pick(path,*d['typed'][i]);r=union(s,pick(path,*d['dispatch'][i]))
        assert t[path]<=s[path]<=r[path]
        add(lang,'task',c,t);add(lang,'typed',c,s);add(lang,'runtime',c,r)
        typed.append(s);runtime.append(r)
    add(lang,'typed_shared','ALL',union(*typed));add(lang,'runtime_shared','ALL',union(*runtime))
    add(lang,'trace_runtime','B02',runtime[1]);add(lang,'trace_runtime_shared','ALL',union(*runtime))
    nonblank={i for i,s in enumerate((ROOT/path).read_text().splitlines(),1) if s.strip()}
    assert nonblank<=union(*runtime)[path],(lang,nonblank-union(*runtime)[path])
# All excluded transport and build sources hashed as well. Pin original execution templates to show what is excluded.
for p in sorted((ROOT/'TB3A/triad-host').glob('*.cs*'))+sorted((ROOT/'TB3A/triad-host/templates').glob('*.triad'))+sorted((ROOT/'TB3B/implementations').glob('*/*')):
    if p.is_file():files[str(p.relative_to(ROOT))]=sha(p)
manifest=dict(version='TB4-v1.0-candidate',languages=L,contracts=C,files=files,rows=rows,
  views=['full','no_imports'],primary='runtime/full/non_whitespace_characters; contract-balanced geometric mean',
  note='Exact source attribution, not rewritten independently compilable submissions. No mutation sources or oracle code.')
with OUT.open('x',encoding='utf8') as f:json.dump(manifest,f,indent=2);f.write('\n')
