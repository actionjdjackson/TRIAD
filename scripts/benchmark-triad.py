#!/usr/bin/env python3
"""Phase 4E.2: reproducible TernaryVm research experiments (Python 3.9+)."""
import argparse
import csv
import datetime as dt
import hashlib
import json
import math
import os
from pathlib import Path
import platform
import re
import statistics
import subprocess
import sys

WORKLOADS = {
    'reference-spill-reuse': ('tir', 0), 'ownership-move': ('tir', 0),
    'ownership-edges': ('tir', 1000), 'last-use-stress': ('triad', 100000),
    'buffer-traversal': ('tir', 32640), 'buffer-vector-add': ('tir', 32896),
    'buffer-copy-stress': ('tir', 1000),
}
MODES = {'paired': '--reuse-reference-slots', 'compact-text': '--compact-text',
         'compact-buffer': '--compact-buffer'}

ALLOCATORS = ('original', 'packed')
OPERATIONS = ('initialize','allocate','size','retain','release','liveword','livespan','diagnostics','snapshot','validate')
MEMORY_KEYS = 'globalReads globalWrites descriptorReads descriptorWrites totalReads totalWrites shiftReads shiftWrites clearedWords initializationWrites activeWords peakActiveWords reservedWords'.split()
ALGORITHM_KEYS = 'firstFitIterations handleLookupIterations liveWordIterations liveSpanIterations diagnosticIterations snapshotIterations validationIterations generationComparisons splits mergeLeft mergeRight referenceUpdates shiftedDescriptors'.split()
ALU_KEYS = 'descriptorEncodes descriptorDecodes descriptorValidations wordValidations fieldExtractions extractedTrits fieldInsertions insertedTrits limbEncodes encodedTrits limbDecodes decodedTrits referenceArithmetic generationArithmetic counterArithmetic'.split()


# Raise ValueError with message when condition is false; otherwise return normally.
def require(condition, message):
    if not condition:
        raise ValueError(message)


# Parse key=value fields from a report line and return their string-valued mapping.
def fields(line):
    return dict(re.findall(r'(\w+)=([^\s]*)', line))


# Return the sole line starting with prefix; reject missing or duplicate records.
def single(lines, prefix):
    matches = [line for line in lines if line.startswith(prefix)]
    require(len(matches) == 1, f'Expected one {prefix!r} line, got {len(matches)}')
    return matches[0]


# Convert the key=value fields of line to an integer dictionary.
def ints(line):
    return {k: int(v) for k, v in fields(line).items()}


# Return the uppercase SHA-256 hex digest of byte data.
def digest(data):
    return hashlib.sha256(data).hexdigest().upper()


# Check that lines identify the selected allocator and no unexpected allocator marker appears.
def allocator_marker(lines, allocator):
    markers = [line for line in lines if line.startswith('ALLOCATOR ')]
    require(markers == (['ALLOCATOR kind=packed'] if allocator == 'packed' else []), 'Allocator selection mismatch')


# Parse and validate the packed allocator's memory, algorithm and ALU records from lines. Return
# the grouped counters or None for the original allocator.
def metadata_report(lines, allocator):
    allocator_marker(lines, allocator)
    metadata = [line for line in lines if line.startswith('METADATA ')]
    if allocator == 'original':
        require(not metadata, 'Unexpected packed metadata report')
        return None
    # Extract one metadata record by prefix, optionally strip a different prefix, require
    # exactly keys and nonnegative integers, and return its counter dictionary.
    def record(prefix, keys, strip=None):
        line = single(metadata, prefix)
        tokens = line[len(prefix if strip is None else strip):].split()
        pairs = [token.split('=', 1) for token in tokens]
        require(all(len(pair)==2 for pair in pairs), f'Malformed {prefix} record')
        require(len(pairs)==len(keys) and set(pair[0] for pair in pairs)==set(keys), f'Unexpected fields: {prefix}')
        values = {key:int(value) for key,value in pairs}
        require(all(value>=0 for value in values.values()), f'Negative counter: {prefix}')
        return values
    # The first prefix includes the first key, unlike the other report prefixes.
    memory = record('METADATA globalReads=', MEMORY_KEYS, strip='METADATA ')
    algorithm = record('METADATA algorithm ', ALGORITHM_KEYS)
    alu = record('METADATA alu ', ALU_KEYS)
    operations = {name:record(f'METADATA operation {name} ', ('calls','reads','writes')) for name in OPERATIONS}
    alu_operations = {name:record(f'METADATA aluOperation {name} ', ALU_KEYS) for name in OPERATIONS}
    require(len(metadata)==3+2*len(OPERATIONS), 'Unexpected metadata record count')
    return dict(memory=memory, algorithm=algorithm, operations=operations, alu=alu, aluOperations=alu_operations)


# Reconcile profile metadata by category, operation, occupancy and algorithm; return 'passed' or
# 'unmeasured' for the original allocator.
def verify_metadata(profile):
    """Validate the current dense-table allocator model, not physical timing."""
    m = profile['metadata']
    if m is None:
        return 'unmeasured'
    mem, alg, ops, alu, work = (m[k] for k in ('memory','algorithm','operations','alu','aluOperations'))
    # Fail with a metadata-qualified label when condition is false.
    def check(condition, label):
        require(condition, 'Metadata reconciliation: ' + label)
    for direction in ('Reads','Writes'):
        check(mem['total'+direction] == mem['global'+direction]+mem['descriptor'+direction], direction+' categories')
        check(mem['total'+direction] == sum(row[direction.lower()] for row in ops.values()), direction+' operation totals')
    check(mem['shiftReads'] == mem['shiftWrites'] == 3*alg['shiftedDescriptors'], 'descriptor shifts')
    check(mem['shiftReads'] <= mem['descriptorReads'], 'shift read subset')
    check(mem['shiftWrites']+mem['clearedWords'] <= mem['descriptorWrites'], 'shift/clear write subsets')
    check(mem['initializationWrites'] == ops['initialize']['writes'] <= mem['totalWrites'], 'initialization writes')
    check(ops['initialize']['reads'] == 0, 'initialization reads')
    check(16 <= mem['activeWords'] <= mem['peakActiveWords'] <= mem['reservedWords'] <= 16+3*4096, 'occupancy bounds')
    check(all((mem[k]-16)%3 == 0 for k in ('activeWords','peakActiveWords','reservedWords')), 'descriptor alignment')
    capacity = (mem['reservedWords']-16)//3
    check(mem['initializationWrites'] == mem['reservedWords']+(7 if capacity else 3), 'initialization layout')
    check(mem['activeWords'] == 16+3*(int(capacity>0)+alg['splits']-alg['mergeLeft']-alg['mergeRight']), 'active descriptor balance')
    check(mem['clearedWords'] == 3*(alg['mergeLeft']+alg['mergeRight']), 'cleared descriptor balance')
    for op in ('initialize','allocate','size','retain','release','diagnostics','snapshot','validate'):
        check(ops[op]['calls'] == profile['allocator']['init' if op=='initialize' else op], op+' call count')
    for op in OPERATIONS:
        if ops[op]['calls'] == 0:
            check(ops[op]['reads'] == ops[op]['writes'] == 0 and not any(work[op].values()), op+' unused operation')
    for op in ('size','liveword','livespan','diagnostics','snapshot','validate'):
        check(ops[op]['writes'] == 0, op+' read-only operation')
    for key in ALU_KEYS:
        check(alu[key] == sum(row[key] for row in work.values()), 'ALU '+key)
    heap = profile['heap']
    check(0 <= heap['pinned'] <= heap['live'] <= heap['peak'] <= capacity, 'heap occupancy')
    check(heap['largestFree'] <= capacity-heap['live'], 'largest free block')
    check(alg['splits'] <= heap['allocations'] <= ops['allocate']['calls'], 'allocation balance')
    check(heap['reclaimed'] <= ops['release']['calls'], 'reclamation balance')
    check(alg['mergeLeft'] <= heap['reclaimed'] and alg['mergeRight'] <= heap['reclaimed'], 'merge balance')
    check(alg['generationComparisons'] <= alg['handleLookupIterations'], 'handle comparisons')
    return 'passed'


# Require left and right to agree on every guest report field except allocator metadata; no
# return value.
def verify_pair(left, right):
    """Same image, same guest report; metadata and host timings intentionally excluded."""
    for key in sorted((set(left)|set(right))-{'metadata'}):
        require(key in left and key in right and left[key] == right[key], 'Cross-allocator mismatch: '+key)


# Parse a VM profile log and guest output bytes, validate expected halt value, counters and
# allocator kind, and return the verified profile with output digest.
def profile_report(log, output, expected, allocator_kind='original'):
    lines = log.splitlines()
    counters = ints(single(lines, 'PROFILE steps='))
    memory = ints(single(lines, 'PROFILE memory '))
    subsets = ints(single(lines, 'PROFILE memorySubset '))
    routing = ints(single(lines, 'PROFILE routing '))
    allocator = ints(single(lines, 'PROFILE allocator '))
    heap = ints(single(lines, 'HEAP '))
    halt = ints(single(lines, 'HALT '))
    groups = {group: {} for group in ('opcode', 'field', 'float', 'sys', 'selector')}
    for line in lines:
        match = re.fullmatch(r'PROFILE (opcode|field|float|sys|selector) ([^=]+)=(\d+)', line)
        if match:
            group, key, count = match.groups()
            require(key not in groups[group], f'Duplicate {group} counter {key}')
            groups[group][key] = int(count)
    steps = counters['steps']
    require(halt['result'] == expected and halt['steps'] == steps, 'Unexpected halt result/steps')
    require(counters['fetchFaults'] == counters['decodeFaults'] == 0, 'Instruction fault')
    require(sum(groups['opcode'].values()) == steps == memory['fetch'], 'Instruction accounting mismatch')
    require(sum(groups['sys'].values()) == groups['opcode'].get('SystemCall', 0), 'SYS accounting mismatch')
    require(sum(groups['selector'].values()) == groups['sys'].get('13', 0), 'Selector accounting mismatch')
    require(sum(groups['opcode'].get(x, 0) for x in ('Branch', 'BranchZero', 'BranchNegative', 'BranchPositive')) == counters['taken'] + counters['notTaken'], 'Branch accounting mismatch')
    require(memory['totalRead'] == sum(memory[k] for k in ('fetch','guestRead','stackRead','monitorRead')), 'Read accounting mismatch')
    require(memory['totalWrite'] == sum(memory[k] for k in ('guestWrite','stackWrite','monitorWrite')), 'Write accounting mismatch')
    require(subsets['copied'] <= memory['monitorRead'] and sum(subsets[k] for k in ('initialized','copied','reclaimed')) <= memory['monitorWrite'], 'Monitor subset accounting mismatch')
    require(heap['live'] == heap['pinned'] and heap['reclaimed'] <= heap['allocations'], 'Unreclaimed dynamic heap or invalid heap count')
    require(routing['packTrits'] == 27*counters['packs'] and routing['unpackTrits'] == 27*counters['unpacks'], 'Handle routing mismatch')
    return dict(counters=counters, memory=memory, subsets=subsets, routing=routing,
                allocator=allocator, heap=heap, groups=groups, result=expected,
                outputSha256=digest(output), steps=steps, metadata=metadata_report(lines, allocator_kind))


# Parse host trial log against profile, allocator and requested warmup/trials. compare selects
# both profiling modes; return raw samples, recomputed summaries and environment.
def host_report(log, profile, warmup, trials, compare, allocator_kind='original'):
    lines = log.splitlines()
    allocator_marker(lines, allocator_kind)
    environment = single(lines, 'BENCHMARK runtime=')
    info = fields(single(lines, 'BENCHMARK warmups='))
    require(info['stop'] == 'Halted' and int(info['result']) == profile['result'], 'Host result mismatch')
    require(int(info['steps']) == profile['steps'] and info['outputSha256'].upper() == profile['outputSha256'], 'Host steps/output mismatch')
    require(int(info['warmups']) == warmup and int(info['trials']) == trials, 'Trial configuration mismatch')
    require(single(lines, 'BENCHMARK equivalence=') == 'BENCHMARK equivalence=PASSED', 'Host equivalence failed')
    require(ints(single(lines, 'HEAP ')) == profile['heap'], 'Host heap mismatch')
    samples = []
    for line in lines:
        if not line.startswith('BENCHMARK trial='):
            continue
        row = fields(line)
        require(row['profile'] in ('True', 'False'), 'Invalid profiling flag')
        sample = {k: int(row[k]) for k in ('trial','ticks','allocatedBytes','gen0','gen1','gen2')}
        sample['ms'] = float(row['ms'])
        sample['profile'] = row['profile'] == 'True'
        require(all(v >= 0 for v in sample.values()) and math.isfinite(sample['ms']) and sample['ms'] > 0, 'Invalid timing sample')
        samples.append(sample)
    summaries = {}
    for mode in ([False, True] if compare else [False]):
        group = [s for s in samples if s['profile'] == mode]
        require([s['trial'] for s in group] == list(range(1, trials+1)), 'Missing/duplicate/reordered trials')
        times = [s['ms'] for s in group]
        median = statistics.median(times)
        half = len(times)//2
        drift = ((statistics.median(times[-half:])/statistics.median(times[:half])-1)*100) if half else None
        summaries[str(mode).lower()] = dict(medianMs=median, p95Ms=sorted(times)[math.ceil(.95*trials)-1],
            minMs=min(times), maxMs=max(times), medianAllocatedBytes=statistics.median(s['allocatedBytes'] for s in group),
            stepsPerSecond=profile['steps']*1000/median, driftPercent=drift,
            driftWarning=drift is not None and abs(drift)>10)
        reported = fields(single(lines, f'BENCHMARK summary profile={mode} '))
        for k in ('medianMs','p95Ms','medianAllocatedBytes','stepsPerSecond'):
            require(math.isclose(float(reported[k]), summaries[str(mode).lower()][k], rel_tol=1e-8), f'Host summary mismatch: {k}')
    require(len(samples) == trials*(2 if compare else 1), 'Unexpected number of trials')
    return dict(environment=environment, samples=samples, summaries=summaries)


# Run args in root with optional env, save stdout, stderr and command at logbase, reject a
# nonzero exit, and return stdout bytes plus decoded stderr.
def command(args, root, logbase, env=None):
    print(' +', ' '.join(map(str, args)), flush=True)
    proc = subprocess.run(list(map(str,args)), cwd=root, env=env, stdin=subprocess.DEVNULL,
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    logbase.with_suffix('.stdout').write_bytes(proc.stdout)
    logbase.with_suffix('.stderr').write_bytes(proc.stderr)
    logbase.with_suffix('.command.json').write_text(json.dumps(list(map(str,args))))
    require(proc.returncode == 0, f'Command failed ({proc.returncode}); see {logbase}.stderr')
    return proc.stdout, proc.stderr.decode('utf-8')


# Write obj to path as formatted JSON, rejecting non-finite floating values.
def write_json(path, obj):
    path.write_text(json.dumps(obj, indent=2, allow_nan=False)+'\n', encoding='utf-8')


# Write rows to path with explicit keys or the union of encountered columns.
def write_csv(path, rows, keys=None):
    if keys is None:
        keys = list(dict.fromkeys(k for row in rows for k in row))
    with path.open('w', newline='', encoding='utf-8') as stream:
        writer = csv.DictWriter(stream, fieldnames=keys)
        writer.writeheader()
        writer.writerows(rows)


# Flatten verified results into one row per timing mode, keeping unmeasured metadata fields null
# rather than zero.
def summary_rows(results):
    rows = []
    for r in results:
        p = r['profile']
        metadata = p.get('metadata')
        extra = dict(metadataAvailable=metadata is not None, metadataTransfers=None, combinedTransfers=None)
        for group, keys in [('memory', MEMORY_KEYS), ('algorithm', ALGORITHM_KEYS), ('alu', ALU_KEYS)]:
            extra.update({f'metadata_{group}_{k}':None for k in keys})
        if metadata is not None:
            for group in ('memory','algorithm','alu'):
                extra.update({f'metadata_{group}_{k}':v for k,v in metadata[group].items()})
            extra['metadataTransfers'] = metadata['memory']['totalReads']+metadata['memory']['totalWrites']
            extra['combinedTransfers'] = p['memory']['totalRead']+p['memory']['totalWrite']+extra['metadataTransfers']
        for mode, stats in r['host']['summaries'].items():
            rows.append(dict(workload=r['workload'], mode=r['mode'], allocator=r.get('allocator','original'), tiered=r['tiered'], profiled=mode,
                codeWords=r['codeWords'], stackWords=r['stackWords'], imageSha256=r['imageSha256'],
                result=p['result'], outputSha256=p['outputSha256'], **p['counters'], **p['memory'],
                totalTransfers=p['memory']['totalRead']+p['memory']['totalWrite'],
                dataTransfers=p['memory']['totalRead']+p['memory']['totalWrite']-p['memory']['fetch'],
                **p['subsets'], **p['routing'], **{'heap_'+k:v for k,v in p['heap'].items()}, **stats, **extra))
    return rows


# Write JSON, summary/trial/operation CSVs and Markdown comparisons into out; retain drift
# warnings.
def reports(out, results):
    rows = summary_rows(results)
    write_json(out/'results.json', results)
    write_csv(out/'summary.csv', rows)
    write_csv(out/'trials.csv', [dict(workload=r['workload'], mode=r['mode'], allocator=r.get('allocator','original'), tiered=r['tiered'], **s)
        for r in results for s in r['host']['samples']])
    operation_rows = []
    for r in results:
        metadata = r['profile'].get('metadata')
        if metadata is not None:
            for name in OPERATIONS:
                operation_rows.append(dict(workload=r['workload'], mode=r['mode'], allocator=r['allocator'], tiered=r['tiered'], operation=name,
                    **metadata['operations'][name], **metadata['aluOperations'][name]))
    write_csv(out/'metadata-operations.csv', operation_rows, ['workload','mode','allocator','tiered','operation','calls','reads','writes']+ALU_KEYS)
    lines = ['# TRIAD research measurements', '', 'Host timings are C# simulator timings, not native ternary hardware measurements.',
             'Logical transfers include instruction fetches; data transfers exclude them.', '',
             '| Workload | Mode | Allocator | Tiered | Profiled | Steps | RAM transfers | Data transfers | Metadata transfers | Median ms | P95 ms | Allocated bytes | Drift warning |',
             '|---|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---|']
    for r in rows:
        lines.append('| {workload} | {mode} | {allocator} | {tiered} | {profiled} | {steps} | {totalTransfers} | {dataTransfers} | {metadataTransfers} | {medianMs:.4f} | {p95Ms:.4f} | {medianAllocatedBytes:.0f} | {driftWarning} |'.format(**dict(r, metadataTransfers=r['metadataTransfers'] if r['metadataAvailable'] else 'N/A')))
    lines += ['', '## Comparisons against paired references', '', '| Workload | Allocator | Tiered | Mode | Guest step reduction | Data transfer reduction | Host speedup |', '|---|---|---|---|---:|---:|---:|']
    bases = {(r['workload'],r['tiered'],r['allocator']):r for r in rows if r['mode']=='paired' and r['profiled']=='false'}
    for r in rows:
        b = bases.get((r['workload'],r['tiered'],r['allocator']))
        if b and r['mode']!='paired' and r['profiled']=='false':
            lines.append(f"| {r['workload']} | {r['allocator']} | {r['tiered']} | {r['mode']} | {100*(1-r['steps']/b['steps']):.2f}% | {100*(1-r['dataTransfers']/b['dataTransfers']):.2f}% | {b['medianMs']/r['medianMs']:.3f}x |")
    lines += ['', 'Metadata N/A means unmeasured, not zero. Combined transfers are available only for packed configurations in summary.csv.', '', 'Drift warning: absolute change between first-half and last-half medians exceeds 10%; no samples discarded.',
              'See verification.json for metadata reconciliation and same-image allocator comparisons.',
              'See environment.json, raw logs and trials.csv for provenance. Cross-image comparisons validate output and result, not identical RAM layouts.']
    (out/'report.md').write_text('\n'.join(lines)+'\n', encoding='utf-8')


# Parse optional argv, create fresh output, execute the requested workload/mode/allocator
# matrix, and return process status after writing verification and failure evidence.
def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--warmup', type=int, default=15)
    parser.add_argument('--trials', type=int, default=20)
    parser.add_argument('--tiered', choices=['enabled','disabled','both'], default='enabled')
    parser.add_argument('--workload', choices=WORKLOADS, action='append')
    parser.add_argument('--mode', choices=MODES, action='append')
    parser.add_argument('--allocator', choices=['original','packed','both'], default='both')
    parser.add_argument('--compare-profile', action='store_true')
    parser.add_argument('--reverse', action='store_true', help='Reverse compilation mode and allocator order')
    parser.add_argument('--max-steps', type=int, default=30000000)
    parser.add_argument('--tir-budget', type=int, default=5000000)
    parser.add_argument('--output', type=Path)
    args = parser.parse_args(argv)
    if not (0<=args.warmup<=1000 and 1<=args.trials<=1000 and args.max_steps>0 and args.tir_budget>0):
        parser.error('Invalid warmup/trial count or execution budget')
    root = Path(__file__).resolve().parents[1]
    stamp = dt.datetime.now(dt.timezone.utc).strftime('%Y%m%dT%H%M%SZ')
    out = (args.output or root/'benchmarks'/stamp).resolve()
    out.mkdir(parents=True, exist_ok=False)
    (out/'logs').mkdir(); (out/'images').mkdir()
    results = []
    verification = dict(schemaVersion=1, complete=False, metadata=[], pairs=[])
    try:
        # Execute cmd in the repository with optional env, logging under name in the current
        # output directory; return stdout and stderr.
        def run(cmd, name, env=None):
            return command(cmd, root, out/'logs'/name, env)
        # Run Git with cmd arguments in the repository and return decoded stdout for provenance.
        def git(*cmd):
            return subprocess.check_output(['git',*cmd], cwd=root).decode('utf-8')
        status = git('status','--porcelain','--untracked-files=all')
        envinfo = dict(schemaVersion=3, utc=stamp, revision=git('rev-parse','HEAD').strip(),
            dirty=bool(status), gitStatus=status, platform=platform.platform(), machine=platform.machine(),
            processor=platform.processor(), python=sys.version, arguments=vars(args).copy(),
            runtimeOverrides={k:v for k,v in os.environ.items() if k.lower().startswith(('dotnet_tiered','complus_tiered','dotnet_gc','complus_gc','dotnet_readytorun','complus_readytorun','dotnet_tc_','complus_tc_'))})
        envinfo['arguments']['output'] = str(out)
        (out/'source.diff').write_text(git('diff','--binary','HEAD'), encoding='utf-8')
        envinfo['untrackedFiles'] = git('ls-files','--others','--exclude-standard').splitlines()
        envinfo['suiteSha256'] = digest(Path(__file__).read_bytes())
        sdk, _ = run(['dotnet','--info'],'dotnet-info')
        envinfo['dotnetInfo'] = sdk.decode('utf-8')
        write_json(out/'environment.json',envinfo)
        build = out/'build'
        run(['dotnet','build','tools/TernaryVm','-c','Release','-o',build],'build')
        vm = ['dotnet',str(build/'TernaryVm.dll')]
        workloads = list(dict.fromkeys(args.workload or WORKLOADS))
        modes = list(dict.fromkeys(args.mode or MODES))
        if args.reverse: modes.reverse()
        tiers = ['enabled','disabled'] if args.tiered=='both' else [args.tiered]
        allocators = list(ALLOCATORS) if args.allocator=='both' else [args.allocator]
        if args.reverse: allocators.reverse()
        for name in workloads:
            extension, expected = WORKLOADS[name]
            source = root/'examples'/'ternary-vm'/f'{name}.{extension}'
            reference = None
            for mode in modes:
                key = f'{name}-{mode}'
                image = out/'images'/f'{key}.tvm'
                _, log = run(vm+['compile',source,'-o',image,MODES[mode],'--tir-budget',args.tir_budget],key+'-compile')
                match = re.search(r'Compiled (\d+) words; (\d+) stack words\.',log)
                require(match is not None,'Missing compiler size report')
                code, stack = map(int,match.groups())
                profiles = {}
                for kind in allocators:
                    flags = ['--packed-allocator'] if kind=='packed' else []
                    runkey = f'{key}-{kind}'
                    output, log = run(vm+['run',image,'--max-steps',args.max_steps,'--profile']+flags,runkey+'-profile')
                    p = profile_report(log,output,expected,kind)
                    verification['metadata'].append(dict(workload=name, mode=mode, allocator=kind, status='pending'))
                    verification['metadata'][-1]['status'] = verify_metadata(p)
                    profiles[kind] = p
                    if len(profiles)==2:
                        verification['pairs'].append(dict(workload=name, mode=mode, imageSha256=digest(image.read_bytes()), status='pending'))
                        verify_pair(profiles['original'], profiles['packed'])
                        verification['pairs'][-1]['status'] = 'passed'
                    if reference is None: reference = output
                    require(output == reference,f'Cross-mode output mismatch: {key}')
                    for tier in tiers:
                        env = os.environ.copy()
                        # Avoid conflicting legacy aliases; leave other runtime settings recorded.
                        for k in list(env):
                            if k.lower() in ('complus_tieredcompilation','dotnet_tieredcompilation'): del env[k]
                        env['DOTNET_TieredCompilation'] = '1' if tier=='enabled' else '0'
                        cmd = vm+['benchmark',image,'--max-steps',args.max_steps,'--warmup',args.warmup,'--trials',args.trials]
                        if args.compare_profile: cmd += ['--compare-profile']
                        _, log = run(cmd+flags,runkey+'-'+tier+'-host',env)
                        host = host_report(log,p,args.warmup,args.trials,args.compare_profile,kind)
                        results.append(dict(workload=name,mode=mode,allocator=kind,tiered=tier,codeWords=code,stackWords=stack,
                            imageSha256=digest(image.read_bytes()),sourceSha256=digest(source.read_bytes()),profile=p,host=host))
                        reports(out,results)
        verification['complete'] = True
        write_json(out/'verification.json', verification)
        write_json(out/'status.json',dict(complete=True,configurations=len(results)))
        print(f'PASS: {len(results)} configurations; reports in {out}')
        return 0
    except (ValueError, KeyError, OSError, subprocess.CalledProcessError) as exc:
        verification['error'] = str(exc)
        for row in verification['metadata']+verification['pairs']:
            if row['status']=='pending': row.update(status='failed', error=str(exc))
        write_json(out/'verification.json',verification)
        write_json(out/'status.json',dict(complete=False,configurations=len(results),error=str(exc)))
        print(f'FAILED: {exc}; partial evidence in {out}',file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())
