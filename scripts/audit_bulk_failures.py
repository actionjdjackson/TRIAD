"""Compare D2G snapshots with every original D2E standard attempt."""
from collections import Counter
import csv
import json
import zipfile
from run_string_bulk_research import jsonl, require, sha
from study_bulk_headroom import STANDARD

PHASES = {3664: ('new',), 3672: ('copySpan',), 3673: ('copySpan',), 3674: ('copySpan',),
          3676: ('relocate', 'staging', 'append', 'inPlace'), 3677: ('pop',)}
KEY = ('workload', 'pattern', 'n', 'policy', 'bulk', 'axis', 'pages', 'workingBudget')


def check(r, failure):
    o = r['profiled']
    if o['Stop'] == 'Halted':
        require(failure is None, 'spurious failure')
        return None
    service = int(o['RegisterWords'].split(',')[5])
    require(o['Trap'] == 'MemoryLimitExceeded' and isinstance(failure, dict), 'missing failure')
    f = failure
    phase = f['Phase']
    require(phase in PHASES[service], 'service mismatch')
    words, free, largest, ids, frames, reclaimed = (f[k] for k in (
        'RequestedWords', 'FreeWords', 'LargestExtent', 'AvailableIdentifiers', 'FreeFrames', 'ReclaimedFrames'))
    require(all(type(x) is int and x >= 0 for x in (words, free, largest, ids, frames, reclaimed)),
            'invalid snapshot')
    require(free == r['pages'] * 729 - o['LiveWords'] and largest <= free and
            frames == o['FreeFrames'] and ids + o['LiveCount'] <= 531441, 'resource accounting')
    require(words == 0 if phase == 'inPlace' else words >= 4, 'extent size')
    if r['bulk'] and r['workload'] == 'accumulate' and service in (3672, 3677):
        require(words == 4 + 20*r['n'], 'full suffix size')
    if phase in ('new', 'copySpan', 'pop') and ids == 0:
        cause = 'identifiers'
    elif words > free:
        cause = 'words'
    elif words > largest:
        cause = 'fragmentation'
    else:
        cause = 'frames'
    require(cause == f['Cause'], 'incorrect cause')
    cold = f['ColdFrames']
    if cause == 'frames':
        require(phase != 'relocate' and type(cold) is int and cold > frames + reclaimed and
                (phase == 'append' or reclaimed == 0), 'cold page accounting')
    else:
        require(cold is None and reclaimed == 0 and phase not in ('staging', 'append', 'inPlace'),
                'unexpected frame evidence')
    return service, cause


def compare(folder, archive):
    require(sha(archive) == STANDARD, 'expected original D2E standard archive')
    with zipfile.ZipFile(archive) as z:
        for name in ('profiles.jsonl', 'groups.jsonl', 'attempts.jsonl'):
            old = [json.loads(line) for line in z.read('experiment/' + name).splitlines()]
            new = jsonl(folder / name)
            if name != 'attempts.jsonl':
                require(old == new, 'changed ' + name)
    require(len(old) == len(new) == 696, 'matrix size')
    counts, adaptive = Counter(), Counter()
    rows = []
    for i, (base, current) in enumerate(zip(old, new)):
        failure = current.pop('failure')
        require(base == current, f'changed attempt {i}')
        result = check(current, failure)
        if result is None:
            continue
        service, cause = result
        counts[cause] += 1
        if current['bulk'] and current['workload'] == 'accumulate' and current['policy'] == 'adaptive':
            adaptive[f'{service}/{cause}'] += 1
        rows.append({**{k: current[k] for k in KEY}, 'service': service, **failure})
    require(len(rows) == 264 and sum(adaptive.values()) == 36, 'attribution coverage')
    with (folder / 'array-failures.csv').open('x', newline='') as f:
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    return dict(baselineSha256=STANDARD, matchedAttempts=696, causes=dict(counts),
                adaptiveAccumulate=dict(adaptive))
