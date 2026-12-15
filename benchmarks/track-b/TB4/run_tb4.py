#!/usr/bin/env python3
"""Read-only Track B verification, source attribution, and candidate evidence freeze."""
import argparse, csv, hashlib, importlib.util, json, math, os, re, shutil, subprocess, sys, tempfile, textwrap
from pathlib import Path
from collections import Counter
sys.dont_write_bytecode=True
HERE=Path(__file__).resolve().parent; ROOT=HERE.parent; BENCH=ROOT.parent; REPO=BENCH.parent
LANGS=('triad','cpp','rust','swift','julia','python'); CONTRACTS=('B01','B02','B03')
CONFIGS=('task','typed','runtime','typed_shared','runtime_shared','trace_runtime','trace_runtime_shared')
FIELDS=('lines','characters','non_whitespace_characters','tokens')
def require(b,msg):
    if not b:raise ValueError(msg)
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def digest(s):return hashlib.sha256(s.encode('utf8')).hexdigest()
def read(p):return json.loads(p.read_text(encoding='utf8'))
def save(p,x):
    with p.open('x',encoding='utf8') as f:json.dump(x,f,ensure_ascii=False,allow_nan=False,indent=2);f.write('\n')
def load(name,p):
    spec=importlib.util.spec_from_file_location(name,p);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m

def prior():
    lock=read(HERE/'tb4-lock.json');require(lock['version']=='TB4-v1.0-candidate','Lock version drift')
    for rel,h in lock['package'].items():require(sha(HERE/rel)==h,'TB4 package drift: '+rel)
    for rel,h in lock['prior'].items():require(sha(ROOT/rel)==h,'Prior evidence drift: '+rel)
    for folder,expected in lock['inventories'].items():
        require(sorted(str(p.relative_to(ROOT)) for p in (ROOT/folder).rglob('*') if p.is_file())==expected,'Evidence inventory drift: '+folder)
    m=read(HERE/'accounting-manifest.json');require(m['version']==lock['version'],'Manifest version drift')
    for rel,h in m['files'].items():require(sha(ROOT/rel)==h,'Source drift: '+rel)
    sys.path.insert(0,str(ROOT/'TB3C'))
    try:
        C=load('tb4_previous',ROOT/'TB3C/run_tb3c.py');probes,plan=C.verify_inputs()
        require(C.verify_run(ROOT/'results/tb3c-r1',{p['id']:p for p in probes},plan)==0,'TB3C failed')
    finally:sys.path.pop(0)
    neg=read(ROOT/'results/tb3c-r1/summary.json')
    for k,v in dict(configurations=42,detected=42,failed=0,blocked=0,probes=978,matched=978,confirmed_mismatches=714).items():require(neg[k]==v,'Incomplete TB3C: '+k)
    require(set(neg['results'])=={f'{l}/NC0{i}' for l in LANGS for i in range(1,8)},'Incomplete mutation matrix')
    static=static_review(C)
    # No missing or duplicate source accounting entries, and exact union for shared views.
    ix={(r['language'],r['configuration'],r['contract']):r for r in m['rows']}
    expected={(l,c,k) for l in LANGS for c in ('task','typed','runtime') for k in CONTRACTS}|{(l,c,'ALL') for l in LANGS for c in ('typed_shared','runtime_shared','trace_runtime_shared')}|{(l,'trace_runtime','B02') for l in LANGS}
    require(len(ix)==len(m['rows']) and set(ix)==expected,'Bad measurement inventory')
    for l in LANGS:
        for c in ('typed','runtime'):
            merged={}
            for k in CONTRACTS:
                for p,lines in ix[l,c,k]['files'].items():merged.setdefault(p,set()).update(lines)
            require({p:sorted(ns) for p,ns in merged.items()}==ix[l,c+'_shared','ALL']['files'],'Bad shared union')
    return m,static

def static_review(C):
    ref=read(ROOT/'TB2D/contract-manifest.json');ids={x['id']:x for x in ref['probes'] if x['status']=='reject'}
    require(len(ids)==21,'Static inventory drift')
    report=read(ROOT/'results/tb3b-static-r1.json');require(report['study']=='TB-3B-S','Static study drift')
    S=ROOT/'TB3B/check_static.py'
    sys.path.insert(0,str(S.parent))
    try: check=load('tb4_static',S)
    finally: sys.path.pop(0)
    result=[dict(language='triad',supported_pass=21,unsupported=0,failed=0,scope='Frozen TB2 static rejections')]
    require({x['language'] for x in report['results']}==set(LANGS)-{'triad'} and len(report['results'])==5,'Static language inventory drift')
    for l in report['results']:
        lang=l['language'];rows=l['probes'];require(len(rows)==21 and {p['id'] for p in rows}==set(ids),'Static case inventory drift')
        require(l['source_hashes']=={str(p.relative_to(ROOT/'TB3B')):sha(p) for p in C.B.sources(lang)},'Static source drift')
        for p in rows:
            ident=p['id'];require(p['contract']==ids[ident]['contract'],'Static contract drift')
            mapped=lang in check.EXPRS and ident in check.IDS
            require(p['status']==('supported/pass' if mapped else 'unsupported'),'Static status drift')
            if mapped:
                good,bad=check.EXPRS[lang][check.IDS.index(ident)]
                for key,expr in [('valid',good),('invalid',bad)]:
                    q=p[key];require(digest(q['source'])==q['sha256'] and expr in q['source'],'Static driver drift')
                require(p['valid']['result']['exit']==0 and p['invalid']['result']['exit'] not in (None,0) and re.search(check.PATTERNS[lang],p['invalid']['result']['stderr']),'Static diagnostic drift')
        n=sum(p['status']=='supported/pass' for p in rows)
        result.append(dict(language=lang,supported_pass=n,unsupported=21-n,failed=0,scope='Submitted baseline API only'))
    return result

def adjusted(text,path):
    if path.endswith('.cs'):prefix=('using ',)
    elif path.endswith('.jl'):prefix=('using ','import ')
    else:prefix=('#include','import ','from ','use ')
    return ''.join(l for l in text.splitlines(True) if not l.startswith(prefix))
def selections(m):
    for row in m['rows']:
        for view in m['views']:
            key='/'.join((row['language'],row['configuration'],row['contract'],view)); parts={}
            for rel,nums in row['files'].items():
                lines=(ROOT/rel).read_text(encoding='utf8').splitlines(True)
                require(nums==sorted(set(nums)) and all(1<=n<=len(lines) for n in nums),'Invalid line selection')
                text=''.join(lines[n-1] for n in nums)
                parts[rel]=text if view=='full' else adjusted(text,rel)
            yield key,parts

def chars(text):return dict(lines=sum(bool(l.strip()) for l in text.splitlines()),characters=len(text.replace('\n','')),non_whitespace_characters=len(''.join(text.split())))
def get_tokens(items,out):
    # Deduplicate identical frontend+source content, but retain each measurement's exact source hash.
    sys.path.insert(0,str(BENCH/'scripts'))
    try:
        import measure,lb3,lb4
    finally:sys.path.pop(0)
    groups={x:{} for x in (*LANGS,'csharp')}
    for key,parts in items:
        for path,text in parts.items():
            lang='csharp' if path.endswith('.cs') else key.split('/')[0]
            groups[lang][digest(text)]=text
    records={}; metadata={}
    def command(cmd,stdin=None):
        r=subprocess.run(list(map(str,cmd)),input=stdin,text=True,encoding='utf8',capture_output=True,timeout=180,check=True)
        return r.stdout
    for lang,group in groups.items():
        hs=list(group);texts=list(group.values());values=[]
        with tempfile.TemporaryDirectory(prefix='.tb4-tokens-',dir=BENCH) as t:
            tmp=Path(t)
            if lang=='triad':
                paths=[]
                for i,text in enumerate(texts):
                    p=tmp/f'{i}.triad';p.write_text(text,encoding='utf8');paths.append(str(p.relative_to(BENCH)))
                streams=measure.triad_tokens(paths)
                for path,text in zip(paths,texts):
                    tokens=streams[path];require(''.join(''.join(tokens).split())==''.join(text.split()),'TRIAD token coverage drift');values.append(len(tokens))
                metadata[lang]=command(['dotnet','--version']).strip()
            elif lang=='cpp':
                values=[measure.cpp_tokens(s) for s in texts];metadata[lang]=command(['clang++','--version']).strip()
            elif lang=='python':
                values=[measure.python_tokens(textwrap.dedent(s)) for s in texts];metadata[lang]=sys.version
            elif lang=='rust':
                values=list(measure.rust_counts('rustc',tmp,texts));metadata[lang]=command(['rustc','-Vv']).strip()
            elif lang=='swift':
                values=[len(s) for s in lb3.tokenize(tmp,texts)];metadata[lang]=command(['swiftc','--version']).strip()
            elif lang=='julia':
                values=[len(s) for s in lb4.tokenize(tmp,texts)];metadata[lang]=command([os.environ.get('JULIA','julia'),'--version']).strip()
            elif lang=='csharp':
                # SDK compiler assemblies, no external NuGet packages.
                for p in (HERE/'csharp-lexer').glob('*'):
                    if p.is_file():shutil.copyfile(p,tmp/p.name)
                command(['dotnet','build',tmp/'Tokens.csproj','-c','Release','--nologo','-v:q','-p:NuGetAudit=false'])
                exe=tmp/'bin/Release/net10.0/Tokens.dll';streams=json.loads(command(['dotnet',exe],json.dumps(['int x = 1; // comment\n',*texts])))
                require(streams[0]==['int','x','=','1',';'],'Roslyn fixture drift')
                values=[len(s) for s in streams[1:]];metadata[lang]={'sdk':command(['dotnet','--version']).strip(),'roslyn_sha256':sha(exe.parent/'Microsoft.CodeAnalysis.CSharp.dll')}
            require(len(values)==len(hs) and all(type(n)==int and n>=0 for n in values),'Token count inventory mismatch '+lang)
            for h,n in zip(hs,values):records[f'{lang}/{h}']=n
        print('Frontend token counts:',lang,len(hs),flush=True)
    # Hash the exact local frontend adapter sources, fixture data and compiler assembly.
    adapter_paths=[Path(measure.__file__),Path(lb3.__file__),Path(lb4.__file__),BENCH/'scripts/suite.py',BENCH/'scripts/compare.py',BENCH/'languages/rust/run.py',BENCH/'languages/swift/Tokens.swift',BENCH/'languages/swift/fixtures.json',BENCH/'languages/julia/tokens.jl',BENCH/'languages/julia/fixtures.json',*sorted(p for p in (BENCH/'languages/triad/lexer').rglob('*') if p.is_file() and not {'bin','obj'}&set(p.parts)),REPO/'src/TRIAD.Cli/bin/Release/net10.0/TRIAD.Compiler.dll']
    require(all(p.is_file() for p in adapter_paths),'Missing Track A adapter source/assembly')
    return dict(counts=records,toolchains=metadata,adapter_hashes={str(p.relative_to(REPO)):sha(p) for p in adapter_paths})

def compute(items,tokens):
    rows=[];used=set()
    for key,parts in items:
        lang,config,contract,view=key.split('/');totals={f:0 for f in FIELDS};pieces=[]
        for path,text in parts.items():
            c=chars(text);h=digest(text);frontend='csharp' if path.endswith('.cs') else lang;k=f'{frontend}/{h}'
            if tokens is not None:used.add(k);c['tokens']=tokens[k];require(type(c['tokens'])==int and c['tokens']>=0,'Invalid token count')
            pieces.append(dict(path=path,sha256=h,frontend=frontend,**c))
            for f,v in c.items():totals[f]+=v
        if tokens is None:totals['tokens']=None
        rows.append(dict(language=lang,configuration=config,contract=contract,view=view,**totals,parts=pieces))
    if tokens is not None:require(used==set(tokens),'Unexpected token inventory')
    return rows

def summarize(rows):
    ix={(r['language'],r['configuration'],r['contract'],r['view']):r for r in rows};out=[]
    for config in ('task','typed','runtime','typed_shared','runtime_shared','trace_runtime','trace_runtime_shared'):
        cs=CONTRACTS if config in ('task','typed','runtime') else (('B02',) if config=='trace_runtime' else ('ALL',))
        for view in ('full','no_imports'):
            for field in FIELDS:
                if ix['triad',config,cs[0],view][field] is None:continue
                for lang in LANGS[1:]:
                    a=[ix['triad',config,c,view][field] for c in cs];b=[ix[lang,config,c,view][field] for c in cs]
                    require(all(v>0 for v in a+b),'Zero metric denominator')
                    rs=[x/y for x,y in zip(a,b)];gm=math.exp(math.fsum(math.log(x) for x in rs)/len(rs))
                    loo=[math.exp(math.fsum(math.log(x) for j,x in enumerate(rs) if j!=i)/(len(rs)-1)) for i in range(len(rs))] if len(rs)>1 else []
                    out.append(dict(configuration=config,view=view,metric=field,comparator=lang,contracts=list(cs),triad_total=sum(a),comparator_total=sum(b),ratios=dict(zip(cs,rs)),geomean=gm,aggregate_ratio=sum(a)/sum(b),leave_one_out_min=min(loo) if loo else None,leave_one_out_max=max(loo) if loo else None))
    return out

def csvout(path,rows):
    with path.open('x',encoding='utf8',newline='') as f:
        fields=['language','configuration','contract','view',*FIELDS];w=csv.DictWriter(f,fieldnames=fields,extrasaction='ignore',lineterminator='\n');w.writeheader();w.writerows(rows)
def verify(out,items,static):
    lock=read(out/'result-lock.json');require(lock['input_lock']==sha(HERE/'tb4-lock.json'),'Wrong TB4 input lock')
    require(set(lock['files'])=={p.name for p in out.iterdir() if p.is_file() and p.name!='result-lock.json'},'Result file inventory drift')
    for p,h in lock['files'].items():require(sha(out/p)==h,'Result drift: '+p)
    env=read(out/'environment.json');require(env['accounting_sha256']==sha(HERE/'accounting-manifest.json'),'Accounting identity drift')
    token=read(out/'token-evidence.json') if env['token_status']=='complete' else None
    require((token is None)==(env['token_status']=='not_measured'),'Token status drift')
    rows=compute(items,token['counts'] if token else None)
    require(rows==read(out/'source-metrics.json'),'Measurement drift')
    require(summarize(rows)==read(out/'comparisons.json'),'Ratio drift')
    require(static==read(out/'static-review.json'),'Static audit drift')
    with (out/'source-metrics.csv').open(newline='',encoding='utf8') as f:
        require(list(csv.DictReader(f))==[{k:('' if r[k] is None else str(r[k])) for k in ['language','configuration','contract','view',*FIELDS]} for r in rows],'CSV drift')
    print('TB4 candidate archive verified:',len(rows),'rows;',env['token_status'],'; publication approval still required.',flush=True)

def main():
    ap=argparse.ArgumentParser(description=__doc__);g=ap.add_mutually_exclusive_group(required=True);g.add_argument('--oracle-only',action='store_true');g.add_argument('--out',type=Path);g.add_argument('--verify-run',type=Path);ap.add_argument('--tokens',action='store_true',help='Run all seven frontend paths; otherwise character metrics only');a=ap.parse_args()
    m,static=prior();items=list(selections(m));print('TB4 frozen accounting:',len(items),'source/view rows; static review complete.',flush=True)
    if a.oracle_only:return
    if a.verify_run:verify(a.verify_run.resolve(),items,static);return
    out=a.out.resolve();out.mkdir(parents=True,exist_ok=False)
    # Character-only evidence is a valid candidate; missing token values are never zero.
    token=get_tokens(items,out) if a.tokens else None
    if token:save(out/'token-evidence.json',token)
    rows=compute(items,token['counts'] if token else None);results=summarize(rows)
    save(out/'source-metrics.json',rows);csvout(out/'source-metrics.csv',rows);save(out/'comparisons.json',results);save(out/'static-review.json',static)
    save(out/'environment.json',dict(study='TB4-v1.0-candidate',accounting_sha256=sha(HERE/'accounting-manifest.json'),token_status='complete' if token else 'not_measured',python=sys.version,publication='Candidate only; independent source review required',evidence='Archived runs verified, not re-executed'))
    save(out/'result-lock.json',dict(input_lock=sha(HERE/'tb4-lock.json'),files={p.name:sha(p) for p in sorted(out.iterdir()) if p.is_file()}))
    verify(out,items,static)
    for r in results:
        if (r['configuration'],r['view'],r['metric'])==('runtime','full','non_whitespace_characters'):
            print(r['comparator'],f"geomean={r['geomean']:.6f}",f"totals={r['triad_total']}/{r['comparator_total']}")
if __name__=='__main__':
    try:main()
    except (ValueError,OSError,KeyError,RuntimeError,subprocess.SubprocessError) as e:sys.exit('TB4: '+str(e))
