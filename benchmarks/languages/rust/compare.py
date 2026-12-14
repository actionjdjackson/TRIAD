"""Summarize source sizes. Only compare the complete, hash-matched LB-1 corpus."""
import csv
import json
from collections import defaultdict
from statistics import geometric_mean
from pathlib import Path
import sys
from run import HERE, MANIFEST, cases, sha

FIELDS = ['lines', 'characters', 'non_whitespace_characters', 'tokens']


def compare(folder):
    report = json.loads((folder / 'verification.json').read_text())
    if report['manifest_sha256'] != sha(MANIFEST.read_bytes()) or report['metrics'] != 'measured':
        raise ValueError('Incomplete run or manifest mismatch')
    ids = {c['id'] for c in cases()}
    passed = {r['id']:r['sha256'] for r in report['cases'] if r['status']=='pass'}
    if set(passed) != ids or len(report['cases']) != len(ids):
        raise ValueError('Need all 47 Rust cases')
    with (HERE/'triad.csv').open() as f:
        tri = {r['case_id']:r for r in csv.DictReader(f)}
    with (folder/'metrics.csv').open() as f:
        rust = list(csv.DictReader(f))
    if len(rust)!=94 or {(r['case_id'], r['view']) for r in rust} != {(k,v) for k in ids for v in ('full','no_imports')}:
        raise ValueError('Missing or duplicate measurements')
    for r in rust:
        if r['sha256'] != passed[r['case_id']]:
            raise ValueError('Measured hash mismatch')
    for view in ('full','no_imports'):
        for field in FIELDS:
            ratios = defaultdict(list)
            total = [0,0]
            for r in rust:
                if r['view']!=view:
                    continue
                k = r['case_id']
                a,b = int(tri[k][field]),int(r[field])
                total[0]+=a
                total[1]+=b
                ratios[k.split('/')[0]].append(a/b)
            means = [geometric_mean(v) for v in ratios.values()]
            sensitivity = [geometric_mean(means[:i]+means[i+1:]) for i in range(len(means))]
            yield [view,field,*total,geometric_mean(means),min(sensitivity),max(sensitivity)]


if __name__=='__main__':
    data=list(compare(Path(sys.argv[1]) if len(sys.argv)>1 else HERE/'baseline'))
    out=csv.writer(sys.stdout,lineterminator='\n')
    out.writerow(['view','measure','triad_total','rust_total','lesson_balanced_ratio','leave_one_out_min','leave_one_out_max'])
    out.writerows(data)
