"""Extend the verified LB-2A Track A snapshot with Swift, preserving the original evidence."""
import argparse
import csv
import json
import subprocess
import tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from compare import summarize
from measure import strip, verify_values
from suite import (ROOT, LANG, SPEC, VIEWS, cases, digest, matches, read_csv,
                   require, save, verified)

BASE = ROOT/'results/lb2a'
SWIFT = ROOT/'languages/swift'
RESULTS = ROOT/'results/lb3'
LOCK = ROOT/'specifications/lb3.json'
LANGUAGES = dict(LANG, swift={'label':'Swift', 'extension':'swift'})
FLAGS = ['-swift-version','6','-Onone']
PILOT = ['polarity/1','width/3','thirds/3','strings/4','quicksort/1']


# Execute cmd with captured text, 120-second timeout and extra subprocess keyword options;
# return CompletedProcess.
def run(cmd, **kw):
    return subprocess.run(cmd, capture_output=True, text=True, timeout=120, **kw)


# Return the exact Swift case inventory with relative paths and SHA-256 source hashes.
def swift_items():
    root = SWIFT/'baseline/sources'
    paths = {c['id']:root/(c['id']+'.swift') for c in cases()}
    require(set(paths.values()) == set(root.rglob('*.swift')), 'Unexpected Swift inventory')
    return [dict(case_id=k, language='swift', path=str(p.relative_to(ROOT)), sha256=digest(p))
            for k,p in paths.items()]


# Compile item with swiftc into temp, execute it and return build/run fields; raise on build
# failure.
def execute(item, temp):
    exe = temp/item['sha256']
    build = run(['swiftc', *FLAGS, '-module-cache-path',temp/'cache',ROOT/item['path'],'-o',exe])
    if build.returncode:
        raise RuntimeError(build.stderr)
    result = run([exe])
    return dict(item, build_status=0, diagnostics=build.stderr.replace(str(ROOT)+'/', ''),
                phase='run', exit=result.returncode, stdout=result.stdout, stderr=result.stderr)


# Require all items and runs to match the suite inventory and expected outputs.
def validate_runs(items, runs):
    lookup = {c['id']:c for c in cases()}
    require(len(items)==len(runs), 'Swift coverage mismatch')
    for item, r in zip(items, runs):
        require(all(r[k]==v for k,v in item.items()) and r['build_status']==0 and
                r['phase']=='run' and matches(lookup[item['case_id']], 'swift', r['exit'],
                                             r['stdout'],r['stderr']), 'Mismatch '+item['case_id'])


# Build the Swift token utility under temp and return token streams for texts, using the host
# Swift libraries.
def tokenize(temp, texts):
    host = Path(run(['xcrun','-f','swiftc'],check=True).stdout.strip()).parents[1]/'lib/swift/host'
    exe = temp/'tokens'
    build = run(['xcrun','swiftc','-module-cache-path',temp/'cache','-I',host,'-L',host,
                 '-Xlinker','-rpath','-Xlinker',host,SWIFT/'Tokens.swift','-o',exe])
    if build.returncode:
        raise RuntimeError(build.stderr)
    fixtures = json.loads((SWIFT/'fixtures.json').read_text())
    # Send inputs as JSON to the compiled token executable and return decoded token streams.
    def tokens(inputs):
        return json.loads(run([exe],input=json.dumps(inputs),check=True).stdout)
    require(tokens([x for x,y in fixtures])==[y for x,y in fixtures], 'Swift token fixture drift')
    require(run([exe],input='["let a = "]').returncode==2, 'Parser accepted malformed source')
    return tokens(texts)


# Yield item, measurement view and source text for each of the full and import-adjusted
# variants.
def sources(items):
    for item in items:
        text = (ROOT/item['path']).read_text(encoding='utf8')
        for view, src in zip(VIEWS,(text,strip(text))):
            yield item, view, src


# Pair items and streams in source order, yielding line, character, non-whitespace and token
# counts.
def measurements(items, streams):
    require(len(streams)==2*len(items), 'Swift stream count mismatch')
    for (item, view, src), tokens in zip(sources(items),streams):
        yield dict(item, view=view, lines=sum(bool(l.strip()) for l in src.splitlines()),
                   characters=len(src.replace('\n','')), non_whitespace_characters=len(''.join(src.split())),
                   tokens=len(tokens))


# Verify the base LB-1 evidence and original measurements; return archived runs and metric rows.
def previous():
    items = verified(BASE)
    rows = read_csv(BASE/'source-metrics.csv')
    verify_values(items,rows)
    report = json.loads((BASE/'verification.json').read_text())
    require(report['track']=='A','Expected Track A')
    return report['runs'], rows


# Create a new CSV at path with row field names and values; fail if it already exists.
def write_csv(path,rows):
    with path.open('x',newline='',encoding='utf8') as f:
        writer = csv.DictWriter(f,fieldnames=list(rows[0]),lineterminator='\n')
        writer.writeheader()
        writer.writerows(rows)


# Yield automated Swift review records for runs with the toolchain version and source identity.
def review(runs,version):
    lookup = {c['id']:c for c in cases()}
    for i,r in enumerate(runs):
        yield dict(case_id=r['case_id'], preset=lookup[r['case_id']]['preset'],
                   language='Swift', track='task', review_state='automated',
                   source_sha256=r['sha256'], toolchain=version.split(' (')[0].replace(' version ', ' '),
                   observed=json.dumps((r['stdout'] or r['stderr']).rstrip(),ensure_ascii=False),
                   case_status='pass', contract_status='pending', evidence='swift-runs.json#/'+str(i),
                   notes='swiftc -swift-version 6 -Onone -module-cache-path CACHE '+
                         r['path']+' -o PROGRAM && ./PROGRAM')


# Execute and tokenize the Swift addition, verify it against the cases and write fresh LB-3
# evidence to out.
def build(out):
    old, rows = previous()
    items = swift_items()
    out.mkdir(parents=True,exist_ok=False)
    version = run(['swiftc','--version'],check=True).stdout.strip()
    save(out/'environment.json',dict(base='lb2a',swiftc=version,flags=FLAGS,pilot=PILOT,
                                    adapter=digest(SWIFT/'Tokens.swift'),fixtures=digest(SWIFT/'fixtures.json')))
    with tempfile.TemporaryDirectory() as td:
        temp = Path(td)
        by_id = {i['case_id']:i for i in items}
        pilot = [by_id[k] for k in PILOT]
        validate_runs(pilot,[execute(i,temp) for i in pilot])
        tokenize(temp,[s for _,_,s in sources(pilot)])
        with ThreadPoolExecutor(3) as pool:
            runs = list(pool.map(lambda i: execute(i,temp),items))
        save(out/'swift-runs.json',runs)
        validate_runs(items,runs)
        streams = tokenize(temp,[s for _,_,s in sources(items)])
    write_csv(out/'swift-review.csv',list(review(runs,version)))
    save(out/'swift-tokens.json',streams)
    rows.extend(measurements(items,streams))
    write_csv(out/'source-metrics.csv',rows)
    write_csv(out/'summary.csv',list(summarize(rows,LANGUAGES)))
    print(len(old)+len(runs),'verified programs,',len(rows),'measurements')


# Verify archived LB-3 evidence in folder against both the base and locked Swift sources,
# returning combined runs and metrics.
def verify(folder=RESULTS):
    old, rows = previous()
    lock = json.loads(LOCK.read_text())
    require(lock['manifest_sha256']==SPEC['manifest_sha256'] and lock['base']==SPEC['version'],
            'Wrong base snapshot')
    items = swift_items()
    require(items==lock['swift'], 'Swift source drift')
    env = json.loads((folder/'environment.json').read_text())
    require(env['flags']==FLAGS and env['adapter']==digest(SWIFT/'Tokens.swift')
            and env['fixtures']==digest(SWIFT/'fixtures.json'), 'Swift adapter drift')
    runs = json.loads((folder/'swift-runs.json').read_text())
    validate_runs(items,runs)
    require(read_csv(folder/'swift-review.csv')==list(review(runs,env['swiftc'])), 'Review drift')
    path = folder/'swift-tokens.json'
    require(digest(path)==lock['tokens_sha256'], 'Swift token drift')
    rows.extend(measurements(items,json.loads(path.read_text())))
    for file, expected in [('source-metrics.csv',rows),('summary.csv',summarize(rows,LANGUAGES))]:
        require(read_csv(folder/file)==[{k:str(v) for k,v in r.items()} for r in expected],
                'Duplicate or changed measurement in '+file)
    return old+runs, rows


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--out',type=Path,help='Run Swift again in a fresh directory')
    args = parser.parse_args()
    if args.out:
        build(args.out)
    runs, rows = verify(args.out or RESULTS)
    print('LB-3 Track A verified:', len(runs), 'programs and',len(rows),'measurements')
