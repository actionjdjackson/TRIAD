"""H1 paired first-growth experiment. The original D2G ZIP is read in place."""
from collections import Counter, defaultdict
import csv
import json
import zipfile
from audit_bulk_failures import check, KEY
from run_string_bulk_research import jsonl, require, sha

D2G = '06b679579baada8f0e2452190331804dbd699297bdca195653bcc9ec9fec8632'


def validate(base, r, steps):
    for k in (*KEY, 'expected', 'sourceHash', 'imageHash', 'initialFree', 'imagePages', 'paddingWords'):
        require(r[k] == base[k], 'unmatched H1 field ' + k)
    o, m = r['profiled'], r['metrics']
    require(o == r['unprofiled'] and o['Steps'] > 0, 'profile disagreement')
    require(o['ImageFrames'] == r['imagePages'] and sum(o[k] for k in (
        'ImageFrames', 'StackFrames', 'HeapFrames', 'FreeFrames')) == 729, 'frames')
    require(o['LiveWords'] <= m['PeakLogicalHeapWords'] <= r['pages']*729 and
            r['peakWorkingFrames'] == m['PeakAllocatedFrames']-r['imagePages'] and
            0 <= r['peakWorkingFrames'] <= r['initialFree'], 'peaks')
    require(r['target'] == 20*r['n'] and r['attempted'] is True, 'first growth missing')
    def bulk(k):
        return m['ManagedStringArrayBulk'+k]
    require(bulk('CandidateAttempts') == bulk('LogicalRejects') + bulk('PhysicalRejects') +
            bulk('Relocations') and bulk('FallbackRelocations') <= bulk('Relocations') and
            bulk('Relocations') <= bulk('PushSuccesses') <= 20 and bulk('PopSuccesses') <= 1,
            'candidate counts')
    if r['accepted'] is True:
        require(r['rejection'] is None and bulk('CandidateAttempts') == bulk('Relocations') == 1
                and bulk('ReplacementWords') == r['target']+4, 'exact relocation mismatch')
    else:
        require(r['accepted'] is False and r['rejection'] in ('extent','staging','append')
                and bulk('CandidateAttempts') >= 2, 'fallback missing')
        require(o == base['profiled'] and r['failure'] == base['failure'], 'fallback outcome changed')
    require(o['Stop'] in ('Halted','Trapped'), 'unexpected stop')
    check(r, r['failure'])
    if o['Stop'] == 'Halted':
        require(o['Trap'] is None and o['Actual'] == 0 and o['Steps'] == steps and
                o['StackPointer'] == 729**3 and all(o[k] == 0 for k in
                ('LiveCount','LiveWords','HeapFrames','HeapPages')) and
                bulk('PushSuccesses') == 20 and bulk('PopSuccesses') == 1 and
                m['ManagedStringArrayParentAllocations'] == m['ManagedStringArrayParentReleases'],
                'H1 teardown or result')
    else:
        require(o['Actual'] is None, 'fabricated trap result')
    if r['axis'] == 'roomy':
        require(o['Stop'] == 'Halted' and r['accepted'], 'roomy H1')


def audit_h1(folder, archive):
    require(sha(archive) == D2G, 'expected the original D2G attribution ZIP')
    with zipfile.ZipFile(archive) as z:
        for name in ('groups.jsonl','profiles.jsonl','attempts.jsonl'):
            baseline = [json.loads(line) for line in z.read('experiment/'+name).splitlines()]
            require(baseline == jsonl(folder/name), 'baseline changed: '+name)
    require(len(baseline) == 696, 'baseline size')
    pairs = [r for r in baseline if r['workload']=='accumulate' and r['policy']=='adaptive' and r['bulk']]
    steps = {r['imageHash']: r['profiled']['Steps'] for r in pairs if r['axis']=='roomy'}
    trials = jsonl(folder/'h1.jsonl')
    require(len(pairs) == len(trials) == 51 and len(steps)==4, 'H1 grid')
    counts = defaultdict(Counter)
    decisions = Counter()
    rows = []
    for b,r in zip(pairs,trials):
        validate(b,r,steps[b['imageHash']])
        decisions[r['rejection'] or 'accepted'] += 1
        a, h = b['profiled'], r['profiled']
        result = {('Halted','Halted'):'bothHalt', ('Halted','Trapped'):'lost',
                  ('Trapped','Halted'):'gained', ('Trapped','Trapped'):'bothTrap'}[a['Stop'],h['Stop']]
        counts[r['axis']][result] += 1
        row = {k:r[k] for k in KEY}
        row.update(result=result, target=r['target'], decision=r['rejection'] or 'accepted')
        for prefix, rec in [('base',b),('h1',r)]:
            failure = rec['failure'] or {}
            row.update({prefix+'Cause': failure.get('Cause'), prefix+'Phase': failure.get('Phase'),
                        prefix+'Steps': rec['profiled']['Steps'], prefix+'PC':rec['profiled']['ProgramCounter'],
                        prefix+'PeakFrames': rec['peakWorkingFrames'],
                        prefix+'PeakWords': rec['metrics']['PeakLogicalHeapWords'],
                        prefix+'Relocations': rec['metrics']['ManagedStringArrayBulkRelocations']})
        rows.append(row)
    with (folder/'h1-pairs.csv').open('x',newline='') as out:
        writer = csv.DictWriter(out,fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    return dict(baselineSha256=D2G, matchedBaseline=696, paired=51, decisions=dict(decisions),
                byAxis={k:dict(v) for k,v in counts.items()})
