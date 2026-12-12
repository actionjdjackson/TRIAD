#!/usr/bin/env python3
"""Phase 3E.7D: reproducible TernaryVm research experiments (Python 3.9+)."""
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


def require(condition, message):
    if not condition:
        raise ValueError(message)


def fields(line):
    return dict(re.findall(r'(\w+)=([^\s]*)', line))


def single(lines, prefix):
    matches = [line for line in lines if line.startswith(prefix)]
    require(len(matches) == 1, f'Expected one {prefix!r} line, got {len(matches)}')
    return matches[0]


def ints(line):
    return {k: int(v) for k, v in fields(line).items()}


def digest(data):
    return hashlib.sha256(data).hexdigest().upper()


def profile_report(log, output, expected):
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
                outputSha256=digest(output), steps=steps)


def host_report(log, profile, warmup, trials, compare):
    lines = log.splitlines()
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


def command(args, root, logbase, env=None):
    print(' +', ' '.join(map(str, args)), flush=True)
    proc = subprocess.run(list(map(str,args)), cwd=root, env=env, stdin=subprocess.DEVNULL,
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    logbase.with_suffix('.stdout').write_bytes(proc.stdout)
    logbase.with_suffix('.stderr').write_bytes(proc.stderr)
    logbase.with_suffix('.command.json').write_text(json.dumps(list(map(str,args))))
    require(proc.returncode == 0, f'Command failed ({proc.returncode}); see {logbase}.stderr')
    return proc.stdout, proc.stderr.decode('utf-8')


def write_json(path, obj):
    path.write_text(json.dumps(obj, indent=2, allow_nan=False)+'\n', encoding='utf-8')


def write_csv(path, rows):
    keys = list(dict.fromkeys(k for row in rows for k in row))
    with path.open('w', newline='', encoding='utf-8') as stream:
        writer = csv.DictWriter(stream, fieldnames=keys)
        writer.writeheader()
        writer.writerows(rows)


def summary_rows(results):
    rows = []
    for r in results:
        p = r['profile']
        for mode, stats in r['host']['summaries'].items():
            rows.append(dict(workload=r['workload'], mode=r['mode'], tiered=r['tiered'], profiled=mode,
                codeWords=r['codeWords'], stackWords=r['stackWords'], imageSha256=r['imageSha256'],
                result=p['result'], outputSha256=p['outputSha256'], **p['counters'], **p['memory'],
                totalTransfers=p['memory']['totalRead']+p['memory']['totalWrite'],
                dataTransfers=p['memory']['totalRead']+p['memory']['totalWrite']-p['memory']['fetch'],
                **p['subsets'], **p['routing'], **{'heap_'+k:v for k,v in p['heap'].items()}, **stats))
    return rows


def reports(out, results):
    rows = summary_rows(results)
    write_json(out/'results.json', results)
    write_csv(out/'summary.csv', rows)
    write_csv(out/'trials.csv', [dict(workload=r['workload'], mode=r['mode'], tiered=r['tiered'], **s)
        for r in results for s in r['host']['samples']])
    lines = ['# TRIAD research measurements', '', 'Host timings are C# simulator timings, not native ternary hardware measurements.',
             'Logical transfers include instruction fetches; data transfers exclude them.', '',
             '| Workload | Mode | Tiered | Profiled | Steps | RAM transfers | Data transfers | Median ms | P95 ms | Allocated bytes | Drift warning |',
             '|---|---|---|---|---:|---:|---:|---:|---:|---:|---|']
    for r in rows:
        lines.append('| {workload} | {mode} | {tiered} | {profiled} | {steps} | {totalTransfers} | {dataTransfers} | {medianMs:.4f} | {p95Ms:.4f} | {medianAllocatedBytes:.0f} | {driftWarning} |'.format(**r))
    lines += ['', '## Comparisons against paired references', '', '| Workload | Tiered | Mode | Guest step reduction | Data transfer reduction | Host speedup |', '|---|---|---|---:|---:|---:|']
    bases = {(r['workload'],r['tiered']):r for r in rows if r['mode']=='paired' and r['profiled']=='false'}
    for r in rows:
        b = bases.get((r['workload'],r['tiered']))
        if b and r['mode']!='paired' and r['profiled']=='false':
            lines.append(f"| {r['workload']} | {r['tiered']} | {r['mode']} | {100*(1-r['steps']/b['steps']):.2f}% | {100*(1-r['dataTransfers']/b['dataTransfers']):.2f}% | {b['medianMs']/r['medianMs']:.3f}x |")
    lines += ['', 'Drift warning: absolute change between first-half and last-half medians exceeds 10%; no samples discarded.',
              'See environment.json, raw logs and trials.csv for provenance. Cross-image comparisons validate output and result, not identical RAM layouts.']
    (out/'report.md').write_text('\n'.join(lines)+'\n', encoding='utf-8')


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--warmup', type=int, default=15)
    parser.add_argument('--trials', type=int, default=20)
    parser.add_argument('--tiered', choices=['enabled','disabled','both'], default='enabled')
    parser.add_argument('--workload', choices=WORKLOADS, action='append')
    parser.add_argument('--mode', choices=MODES, action='append')
    parser.add_argument('--compare-profile', action='store_true')
    parser.add_argument('--reverse', action='store_true', help='Reverse compilation mode order')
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
    try:
        def run(cmd, name, env=None):
            return command(cmd, root, out/'logs'/name, env)
        def git(*cmd):
            return subprocess.check_output(['git',*cmd], cwd=root).decode('utf-8')
        status = git('status','--porcelain','--untracked-files=all')
        envinfo = dict(schemaVersion=1, utc=stamp, revision=git('rev-parse','HEAD').strip(),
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
                output, log = run(vm+['run',image,'--max-steps',args.max_steps,'--profile'],key+'-profile')
                p = profile_report(log,output,expected)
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
                    _, log = run(cmd,key+'-'+tier+'-host',env)
                    host = host_report(log,p,args.warmup,args.trials,args.compare_profile)
                    results.append(dict(workload=name,mode=mode,tiered=tier,codeWords=code,stackWords=stack,
                        imageSha256=digest(image.read_bytes()),sourceSha256=digest(source.read_bytes()),profile=p,host=host))
                    reports(out,results)
        write_json(out/'status.json',dict(complete=True,configurations=len(results)))
        print(f'PASS: {len(results)} configurations; reports in {out}')
        return 0
    except (ValueError, KeyError, OSError, subprocess.CalledProcessError) as exc:
        write_json(out/'status.json',dict(complete=False,configurations=len(results),error=str(exc)))
        print(f'FAILED: {exc}; partial evidence in {out}',file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())
