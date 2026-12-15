#!/usr/bin/env python3
"""Read-only verification of the TB-2D frozen reference evidence."""
import collections
import hashlib
import json
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
LOCK = HERE / 'tb2d-lock.json'
RUN = ROOT / 'results/tb2-r1'

def require(ok, msg):
    if not ok:
        raise ValueError(msg)

def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()

def read(p):
    return json.loads(p.read_text(encoding='utf8'))

def audit():
    lock = read(LOCK)
    require(lock['version'] == 'TB-2D-v1.0', 'Unexpected lock version')
    actual = {str(p.relative_to(ROOT)) for p in RUN.rglob('*') if p.is_file()}
    require(actual == {k for k in lock['files'] if k.startswith('results/tb2-r1/')}, 'Reference evidence inventory changed')
    for rel, expected in lock['files'].items():
        p = ROOT / rel
        require(p.is_file() and sha(p) == expected, 'Missing or changed file: ' + rel)
    # Import only after verifying pinned source; avoid generating tracked caches.
    sys.dont_write_bytecode = True
    sys.path.insert(0, str(ROOT / 'TB2'))
    import run_tb2 as ref
    env = read(RUN / 'environment.json')
    require(env['commit']['exit'] == 0 and env['commit']['stdout'].strip() == lock['compiler_revision'], 'Compiler revision mismatch')
    require(env['status'] == {'exit':0,'stdout':'?? benchmarks/track-b/\n','stderr':''}, 'Historical status mismatch')
    require(all(re.fullmatch('[0-9a-f]{64}',v) for v in env['assemblies'].values()) and 'triad.dll' in env['assemblies'], 'Assembly metadata invalid')
    require(set(env['inputs']) == set(lock['recorded_inputs']), 'Recorded input inventory mismatch')
    require(all(sha(ROOT/k) == v for k,v in env['inputs'].items()), 'Recorded input hash mismatch')
    vectors = ref.verify_oracle(ROOT/'track-b-pilot/pilot-vectors.json')
    cases = list(ref.cases(vectors))
    rows = read(RUN/'verification.json')
    require(len(vectors)==126 and len(cases)==len(rows)==183, 'Probe inventory size mismatch')
    require(len({c['id'] for c in cases})==183, 'Duplicate probe ID')
    manifest = [{k:v for k,v in c.items() if k!='source'} for c in cases]
    require(manifest == read(HERE/'contract-manifest.json')['probes'], 'Contract manifest differs from regenerated probes')
    for c,r in zip(cases,rows):
        ident=c['id']; p=RUN/'drivers'/(ident+'.triad')
        require(all(r[k]==v for k,v in c.items() if k!='source'), 'Expected metadata drift: '+ident)
        require(p.read_text(encoding='utf8')==c['source'] and sha(p)==r['source_sha256'], 'Driver mismatch: '+ident)
        cmd=r['command']; mode='check' if c['status']=='reject' else 'run'
        require(len(cmd)==4 and cmd[0]=='dotnet' and cmd[1].endswith('/src/TRIAD.Cli/bin/Release/net10.0/triad.dll') and cmd[2]==mode and cmd[3].endswith('/benchmarks/track-b/results/tb2-r1/drivers/'+ident+'.triad'), 'Command mismatch: '+ident)
        require(r['passed'] is True and ref.matches(c,r['observed']), 'Outcome mismatch: '+ident)
    counts=collections.Counter(r['kind'] for r in rows)
    require(read(RUN/'summary.json')=={k:{'total':v,'passed':v} for k,v in counts.items()}, 'Summary mismatch')
    require(dict(collections.Counter(r['status'] for r in rows))=={'ok':138,'overflow':24,'reject':21}, 'Outcome inventory mismatch')
    print('TB-2D verified: 183/183 archived probes; 162 runtime, 21 static')
    print('Reference revision:',lock['compiler_revision'])
    print('Pending: dynamic boundary adapters, executable negative controls, comparator validation.')

if __name__=='__main__':
    try: audit()
    except (ValueError, OSError, KeyError, TypeError, AssertionError) as e:
        sys.exit('TB-2D verification failed: '+str(e))
