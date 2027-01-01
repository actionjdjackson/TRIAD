"""D2G offline logical replay. Requires original D2G and D2E archives."""
import collections
import json
from pathlib import Path
import sys
import tempfile
import zipfile
from audit_bulk_failures import compare
from audit_string_bulk_pressure import audit_pressure
from run_string_bulk_research import require, sha
from study_bulk_headroom import grow, take, release, HEADER


# Replay 20 appends of n elements under budget words and policy, followed by copies suffix
# allocations; return failure geometry (or None), relocation count and replacement volume.
def replay(n, budget, policy, copies=2):
    old, free = (0, HEADER), [(HEADER, budget-HEADER)]
    moves = volume = 0
    # Snapshot the first failure at phase with request words, total free and largest extent,
    # plus cumulative moves and volume.
    def stop(phase, request):
        sizes = [w for _, w in free]
        return (phase, request, sum(sizes), max(sizes, default=0)), moves, volume
    for length in range(n, 20*n+1, n):
        if length + HEADER <= old[1]:
            continue
        cap = old[1]-HEADER
        if policy in ('adaptive', 'pair'):
            plan = grow(free, old, length, policy)
            if plan is None:
                return stop('relocate', HEADER+max(length, (3*cap+1)//2))
            _, old, free = plan
        else:
            target = {'three-halves': (3*cap+1)//2, 'double': 2*cap,
                      'triple': 3*cap, 'exact': 20*n}[policy]
            words = HEADER + max(length, target)
            result = take(free, words)
            if not result:
                return stop('relocate', words)
            address, pending = result
            free = release(pending, old)
            old = address, words
        moves += 1
        volume += old[1]
    for phase in ('pop', 'copySpan')[:copies]:
        result = take(free, HEADER+20*n)
        if not result:
            return stop(phase, HEADER+20*n)
        _, free = result
    return None, moves, volume


# Validate the original pressure archive at path against baseline, calibrate persistent
# prefixes, compare 88 logical records to replay and print analytical alternative completions.
def study(path, baseline):
    require(sha(path) == '06b679579baada8f0e2452190331804dbd699297bdca195653bcc9ec9fec8632',
            'Expected original D2G archive')
    with zipfile.ZipFile(path) as z, tempfile.TemporaryDirectory() as tmp:
        require(z.testzip() is None, 'ZIP integrity')
        root = Path(tmp)
        for name in z.namelist():
            if name.startswith('experiment/') and not name.endswith('.csv'):
                p = root / name
                p.parent.mkdir(parents=True, exist_ok=True)
                p.write_bytes(z.read(name))
        folder = root / 'experiment'
        summary = audit_pressure(folder)
        summary['attribution'] = compare(folder, baseline)
        require(summary == json.loads(z.read('summary.json')), 'summary mismatch')
        for p in folder.glob('*.csv'):
            require(p.read_bytes().replace(b'\r\n', b'\n') ==
                    z.read('experiment/'+p.name).replace(b'\r\n', b'\n'), 'CSV mismatch')
        print(summary['attribution'])
        rows = [json.loads(line) for line in z.read('experiment/attempts.jsonl').splitlines()]
    data = [r for r in rows if r['bulk'] and r['workload']=='accumulate' and r['axis']=='logical']
    # Calibrate four persistent prefixes from failed pop calls before any
    # suffix is issued. The 20-batch triple trajectory ends at 27 batches.
    prefixes = {(r['pattern'],r['n']): r['profiled']['LiveWords']-HEADER-27*r['n']
                for r in data if r['policy']=='adaptive' and r['failure'] and r['failure']['Phase']=='pop'}
    require(len(prefixes)==4 and len(data)==88, 'incomplete replay matrix')
    print('calibrated prefixes', prefixes)
    totals = collections.Counter()
    for r in data:
        n = r['n']
        budget = r['pages']*729-prefixes[r['pattern'],n]
        p = r['policy']
        failure, moves, volume = replay(n, budget, p)
        f = r['failure']
        expected = tuple(f[k] for k in ('Phase','RequestedWords','FreeWords','LargestExtent')) if f else None
        m = r['metrics']
        require((failure, moves, volume)==(expected,m['ManagedStringArrayBulkRelocations'],
                m['ManagedStringArrayBulkReplacementWords']), 'replay mismatch '+str((p,n,budget,failure,expected)))
        totals[p] += int(failure is None)
        if p=='adaptive':
            for candidate, copies in [('pair',2),('exact',2),('adaptive',1),('exact',1)]:
                outcome = replay(n,budget,candidate,copies)[0]
                totals[f'{candidate}/{copies}'] += int(outcome is None)
    print('88 baseline records matched. Logical completions out of 22',dict(totals))


if __name__=='__main__':
    study(Path(sys.argv[1]), Path(sys.argv[2]))
