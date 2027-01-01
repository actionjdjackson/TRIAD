"""Compile and run standalone Julia presets against the verified LB-3 snapshot."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

import lb3
from compare import summarize
from suite import ROOT, VIEWS, cases, digest, matches, read_csv, require, save

JULIA = ROOT/'languages/julia'
RESULTS = ROOT/'results/lb4'
LOCK = ROOT/'specifications/lb4.json'
LANGUAGES = dict(lb3.LANGUAGES, julia={'label':'Julia', 'extension':'jl'})
FLAGS = ['--startup-file=no','--history-file=no','--color=no','--threads=1']
PILOT = lb3.PILOT


# Build the Julia source inventory for ids with relative paths and hashes; reject extra sources
# for a full suite.
def items_for(ids):
    root = JULIA/'baseline/sources'
    paths = {key:root/(key+'.jl') for key in ids}
    if len(paths)==47:
        require(set(paths.values())==set(root.rglob('*.jl')), 'Unexpected Julia inventory')
    return [dict(case_id=k, language='julia', path=str(p.relative_to(ROOT)), sha256=digest(p))
            for k,p in paths.items()]


# Yield each item and source text for full and import-adjusted measurement views.
def sources(items):
    for item in items:
        text = (ROOT/item['path']).read_text(encoding='utf8')
        adjusted = ''.join(line for line in text.splitlines(True) if not line.startswith(('using ','import ')))
        for view,src in zip(VIEWS,(text,adjusted)):
            yield item,view,src


# Require the Julia items and runs to agree with case identity and expected behavior.
def validate(items,runs):
    lookup = {c['id']:c for c in cases()}
    require(len(items)==len(runs),'Julia coverage mismatch')
    for item,r in zip(items,runs):
        require(all(r[k]==v for k,v in item.items()) and r['phase']=='run'
                and matches(lookup[item['case_id']],'julia',r['exit'],r['stdout'],r['stderr']),
                'Julia outcome mismatch '+item['case_id']+' '+repr((r['stdout'],r['stderr']))[:500])


# Invoke Julia with isolated depot, fixed flags, temp working directory, args and stdin; return
# captured process result.
def invoke(temp,*args,stdin=''):
    exe = os.environ.get('JULIA','julia')
    env = dict(os.environ,JULIA_DEPOT_PATH=str(temp)+os.pathsep,JULIA_LOAD_PATH='@stdlib',
               OPENBLAS_NUM_THREADS='1')
    return subprocess.run([exe,*FLAGS,*args],env=env,cwd=temp,text=True,encoding='utf8',
                          capture_output=True,input=stdin,timeout=120)


# Run a Julia item in temp and return its run record, including exit code and output streams.
def execute(temp,item):
    result = invoke(temp,ROOT/item['path'])
    return dict(item,phase='run',exit=result.returncode,stdout=result.stdout,stderr=result.stderr)


# Hex-encode texts for the Julia tokenizer in temp, check process and stream coverage, and
# return decoded token streams.
def tokenize(temp,texts):
    data = ''.join(text.encode().hex()+'\n' for text in texts)
    result = invoke(temp,JULIA/'tokens.jl',stdin=data)
    require(result.returncode==0 and not result.stderr, result.stderr[:800])
    streams = [[bytes.fromhex(t).decode() for t in line.split()] for line in result.stdout.splitlines()]
    require(len(streams)==len(texts),'JuliaSyntax size mismatch')
    return streams


# Run the pinned Julia pilot cases and verify tokenizer fixture behavior in temp before
# measuring the full suite.
def pilot(temp):
    items = items_for(PILOT)
    runs = [execute(temp,i) for i in items]
    validate(items,runs)
    fixtures = json.loads((JULIA/'fixtures.json').read_text())
    actual = tokenize(temp,[text for text,_ in fixtures])
    for tokens,(text,expected) in zip(actual,fixtures):
        require(tokens==expected, f'Fixture mismatch {text!r}: {tokens}')
    bad = invoke(temp,JULIA/'tokens.jl',stdin='x ='.encode().hex()+'\n')
    require(bad.returncode!=0 and 'ParseError' in bad.stderr,'Malformed source was not rejected')
    tokenize(temp,[s for _,_,s in sources(items)])
    print('Pilot and lexer fixtures passed',flush=True)


# Pair items and token streams to yield source metric rows for both views.
def measurements(items,streams):
    require(len(streams)==2*len(items),'Julia token inventory mismatch')
    for (item,view,src),tokens in zip(sources(items),streams):
        yield dict(item,view=view,lines=sum(bool(l.strip()) for l in src.splitlines()),
                   characters=len(src.replace('\n','')),non_whitespace_characters=len(''.join(src.split())),
                   tokens=len(tokens))


# Yield automated Julia review records for runs with version, source hash and case metadata.
def review(runs,version):
    lookup = {c['id']:c for c in cases()}
    for i,r in enumerate(runs):
        yield dict(case_id=r['case_id'],preset=lookup[r['case_id']]['preset'],language='Julia',
                   track='task',review_state='automated',source_sha256=r['sha256'],toolchain=version,
                   observed=json.dumps((r['stdout'] or r['stderr']).rstrip(),ensure_ascii=False),
                   case_status='pass',contract_status='pending',evidence='julia-runs.json#/'+str(i),
                   notes=' '.join(['julia',*FLAGS,r['path']]))


# Verify the earlier snapshot, run the Julia suite and tokenizer and write fresh combined LB-4
# evidence into out.
def build(out):
    old,rows = lb3.verify()
    with tempfile.TemporaryDirectory() as td:
        temp = Path(td)
        version = invoke(temp,'-e','print(VERSION, " ", Sys.MACHINE)')
        require(version.returncode==0 and version.stdout,version.stderr)
        pilot(temp)
        if out is None:
            return
        items = items_for([c['id'] for c in cases()])
        out.mkdir(parents=True,exist_ok=False)
        save(out/'environment.json',dict(base='LB-3.1',julia=version.stdout,flags=FLAGS,
             pilot=PILOT,adapter=digest(JULIA/'tokens.jl'),fixtures=digest(JULIA/'fixtures.json')))
        with ThreadPoolExecutor(3) as pool:
            runs = list(pool.map(lambda i:execute(temp,i),items))
        save(out/'julia-runs.json',runs)
        validate(items,runs)
        streams = tokenize(temp,[s for _,_,s in sources(items)])
    save(out/'julia-tokens.json',streams)
    lb3.write_csv(out/'julia-review.csv',list(review(runs,version.stdout)))
    rows.extend(measurements(items,streams))
    lb3.write_csv(out/'source-metrics.csv',rows)
    lb3.write_csv(out/'summary.csv',list(summarize(rows,LANGUAGES)))
    print(len(old)+len(runs),'verified programs,',len(rows),'measurements')


# Revalidate archived LB-4 data in folder against the prior snapshot and Julia integrity lock;
# return combined runs and metrics.
def verify(folder=RESULTS):
    old,rows = lb3.verify()
    lock = json.loads(LOCK.read_text())
    items = items_for([c['id'] for c in cases()])
    require(lock['base_sha256']==digest(lb3.LOCK) and lock['julia']==items, 'Julia source drift')
    env = json.loads((folder/'environment.json').read_text())
    require(env['julia']==lock['toolchain'] and env['flags']==FLAGS and env['pilot']==PILOT
            and env['adapter']==digest(JULIA/'tokens.jl')
            and env['fixtures']==digest(JULIA/'fixtures.json'), 'Julia toolchain or adapter drift')
    runs = json.loads((folder/'julia-runs.json').read_text())
    validate(items,runs)
    require(read_csv(folder/'julia-review.csv')==list(review(runs,env['julia'])), 'Review drift')
    path = folder/'julia-tokens.json'
    require(digest(path)==lock['tokens_sha256'],'Julia token drift')
    rows.extend(measurements(items,json.loads(path.read_text())))
    for file, expected in [('source-metrics.csv',rows),('summary.csv',summarize(rows,LANGUAGES))]:
        require(read_csv(folder/file)==[{k:str(v) for k,v in r.items()} for r in expected],
                'Duplicate or changed measurement in '+file)
    return old+runs, rows


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    group = parser.add_mutually_exclusive_group()
    group.add_argument('--out',type=Path,help='Execute Julia in a fresh output directory')
    group.add_argument('--pilot',action='store_true',help='Only run pilot and lexer fixtures')
    args = parser.parse_args()
    if args.pilot or args.out:
        if not shutil.which(os.environ.get('JULIA','julia')):
            parser.error('Install Julia or set JULIA to the executable path')
        build(args.out)
        if args.pilot or not LOCK.exists():
            raise SystemExit(0)
    runs,rows = verify(args.out or RESULTS)
    print('LB-4 Track A verified:',len(runs),'programs and',len(rows),'measurements')
