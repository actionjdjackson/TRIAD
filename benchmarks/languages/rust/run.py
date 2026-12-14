"""Run standalone LB-2 Rust cases, then measure only validated sources."""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import platform
import shutil
import subprocess
import sys
from programs import PILOT, program

HERE = Path(__file__).resolve().parent
MANIFEST = HERE.parents[2] / 'docs' / 'TRIAD-LB1-cases.json'
FLAGS = ['--edition=2021', '-C', 'overflow-checks=yes', '-C', 'opt-level=0']
FIXTURES = [
    ('let a = -2;', 6), ('a <= 0', 4), ('1.25', 1), ('"😀"', 1),
    (r'"a\"b"', 1), ('println!("{a}");', 6), ('/* ignored */ x', 1),
    ('use std::cmp::Ordering;', 9), ('fn main() {}', 6),
]


def sha(data):
    return hashlib.sha256(data).hexdigest()


def cases():
    rows = json.loads(MANIFEST.read_text(encoding='utf8'))['cases']
    indexed = {r['id']: r for r in rows}
    if len(indexed) != 47 or len(rows) != 47 or not set(PILOT) <= indexed.keys():
        raise ValueError('LB-1 case inventory changed')
    return [indexed[k] for k in PILOT] + [r for r in rows if r['id'] not in PILOT]


def expected(c):
    e = c['expected']
    if e['status'] == 'overflow':
        return (1, '', 'Overflow\n')
    v = e['value']
    text = str(e.get('display', v))
    if isinstance(v, dict):
        text = f"{v['printed']}\n{v['maximum']}"
    return (0, text + '\n', '')


def invoke(cmd, cwd, timeout=45):
    return subprocess.run(cmd, cwd=cwd, text=True, encoding='utf8', capture_output=True, timeout=timeout)


def check_run(c, path, rustc, root):
    exe = path.with_suffix('.exe')
    cmd = [rustc, *FLAGS, '--crate-name', 'sample', str(path), '-o', str(exe)]
    built = invoke(cmd, root)
    result = dict(build_status=built.returncode, diagnostics=built.stderr, command=['rustc', *cmd[1:]])
    if built.returncode:
        return dict(result, status='fail', phase='build')
    run = invoke([str(root / exe)], root, 5)
    (root / exe).unlink()
    observed = (run.returncode, run.stdout, run.stderr)
    ok = observed == expected(c)
    return dict(result, status='pass' if ok else 'fail', phase='run',
                exit=run.returncode, stdout=run.stdout, stderr=run.stderr)


def token_counts(rustc, root, sources):
    # Compile the counter once and measure all source streams in one client.
    lib = 'metric_tokens.dll' if sys.platform == 'win32' else 'libmetric_tokens.' + ('dylib' if sys.platform == 'darwin' else 'so')
    parts = [s for s, _ in FIXTURES] + sources
    lines = ['fn main() {'] + ['println!("{}", metric_tokens::size!{\n' + s + '\n});' for s in parts] + ['}']
    (root / 'tokens.rs').write_bytes((HERE / 'tokens.rs').read_bytes())
    (root / 'counter.rs').write_text('\n'.join(lines), encoding='utf8')
    for cmd in ([rustc, *FLAGS, '--crate-name', 'metric_tokens', '--crate-type', 'proc-macro', 'tokens.rs', '-o', lib],
                [rustc, *FLAGS, 'counter.rs', '--extern', 'metric_tokens='+lib, '-o', 'counter.exe']):
        p = invoke(cmd, root)
        if p.returncode:
            raise ValueError(p.stderr)
    p = invoke([str(root / 'counter.exe')], root)
    if p.returncode:
        raise ValueError(p.stderr)
    counts = list(map(int, p.stdout.splitlines()))
    if len(counts) != len(parts) or counts[:len(FIXTURES)] != [v for _, v in FIXTURES]:
        raise ValueError('Rust token fixture mismatch: '+str(counts[:len(FIXTURES)]))
    for f in [lib, 'counter.exe']:
        (root / f).unlink()
    return counts[len(FIXTURES):]


def strip_imports(src):
    return ''.join(line for line in src.splitlines(True) if not line.startswith('use '))


def metrics(rows, rustc, root):
    sources = [text for r in rows for text in (r['source'], strip_imports(r['source']))]
    counts = token_counts(rustc, root, sources)
    with (root / 'metrics.csv').open('w', newline='', encoding='utf8') as f:
        w = csv.writer(f)
        w.writerow(['case_id','language','sha256','view','lines','characters','non_whitespace_characters','tokens'])
        for i, (src, n) in enumerate(zip(sources, counts)):
            row = rows[i//2]
            w.writerow([row['id'],'Rust',row['sha256'],('full','no_imports')[i%2],
                        sum(bool(l.strip()) for l in src.splitlines()),len(src.replace('\n','')),
                        len(''.join(src.split())),n])


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--out', type=Path, required=True, help='New directory for evidence and .rs sources')
    ap.add_argument('--pilot', action='store_true', help='Only the five pilot inputs')
    ap.add_argument('--emit-only', action='store_true', help='Write sources without executing or measuring')
    args = ap.parse_args()
    root = args.out.resolve()
    root.mkdir(parents=True, exist_ok=False)
    rustc = shutil.which('rustc')
    selected = cases()[:5] if args.pilot else cases()
    report = dict(manifest_sha256=sha(MANIFEST.read_bytes()),platform=platform.platform(),
                  python=platform.python_version(),flags=FLAGS,track='A',metrics='pending',cases=[])
    rows = report['cases']
    for c in selected:
        src = program(c)
        rel = Path('sources') / (c['id']+'.rs')
        (root / rel).parent.mkdir(exist_ok=True, parents=True)
        (root / rel).write_bytes(src.encode())
        rows.append(dict(id=c['id'],path=str(rel),source=src,sha256=sha(src.encode()),
                         status='pending',contract='pending',expected=expected(c)))
    try:
        if args.emit_only:
            return 0
        if not rustc:
            report['error'] = 'rustc unavailable'
            for r in rows:
                r['status'] = 'blocked'
            return 2
        version = invoke([rustc,'-Vv'],root)
        if version.returncode:
            raise ValueError(version.stderr)
        report['compiler'] = version.stdout
        for i, (c, row) in enumerate(zip(selected, rows)):
            if i == 5 and any(r['status'] != 'pass' for r in rows[:5]):
                report['error'] = 'Pilot failed. Remaining cases pending.'
                return 1
            try:
                row.update(check_run(c,Path(row['path']),rustc,root))
            except (subprocess.TimeoutExpired,OSError) as e:
                row.update(status='blocked',reason=str(e))
            print(row['id'], row['status'], flush=True)
        if any(r['status'] != 'pass' for r in rows):
            return 1
        metrics(rows, rustc, root)
        report['metrics'] = 'measured'
        return 0
    except (ValueError, OSError, subprocess.TimeoutExpired) as e:
        report['error'] = str(e)
        return 2
    finally:
        for row in rows:
            row.pop('source')
        (root / 'verification.json').write_text(json.dumps(report,indent=2,ensure_ascii=False)+'\n',encoding='utf8')
        print(sum(r['status']=='pass' for r in rows),'/',len(rows),'passed;',report.get('error',report['metrics']))


if __name__ == '__main__':
    sys.exit(main())
