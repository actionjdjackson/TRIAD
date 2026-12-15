#!/usr/bin/env python3
"""Read-only historical evidence verification; optional clean checkout anchor."""
import argparse
import hashlib
import json
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
REPO = ROOT.parent.parent
VERSION = 'TB4R2C-v1.1-pre-LANG-IO1'
RUN = 'results/tb4r2b-full-r1'
FIELDS = ('lines', 'characters', 'non_whitespace_characters', 'tokens')
LANGS = ('triad', 'cpp', 'rust', 'swift', 'julia', 'python')


def require(condition, message):
    if not condition:
        raise ValueError(message)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def read(path):
    return json.loads(path.read_text(encoding='utf-8'))


def save_new(path, data):
    # Do not overwrite even an unsuccessful historical anchor.
    with path.open('x', encoding='utf-8') as f:
        json.dump(data, f, indent=2, ensure_ascii=False, allow_nan=False)
        f.write('\n')


def summary(root):
    old = root / 'results/tb4-full-r1'
    new = root / RUN
    rows = read(new / 'source-metrics.json')
    comps = read(new / 'comparisons.json')
    oldrows = read(old / 'source-metrics.json')
    oldcomps = read(old / 'comparisons.json')
    tokens = read(new / 'token-evidence.json')
    require(len(rows) == 192 and len(comps) == 320, 'Amended row inventory mismatch')
    require(len(oldrows) == 156 and len(oldcomps) == 280, 'Historical row inventory mismatch')
    require(all(type(r[f]) is int and r[f] > 0 for r in rows + oldrows for f in FIELDS), 'Incomplete metric')
    require(read(new / 'environment.json')['token_status'] == 'complete', 'Missing amended tokens')
    require(read(old / 'environment.json')['token_status'] == 'complete', 'Missing historical tokens')
    require(set(tokens['toolchains']) == set(LANGS) | {'csharp'}, 'Frontend set drift')
    def shared(rs, configurations):
        return {c: {r['language']: {f: r[f] for f in FIELDS} for r in rs
                    if r['configuration'] == c and r['contract'] == 'ALL' and r['view'] == 'full'}
                for c in configurations}
    def primary(cs):
        selected = [r for r in cs if (r['configuration'], r['view'], r['metric']) ==
                    ('runtime', 'full', 'non_whitespace_characters')]
        require(len(selected) == 5 and {r['comparator'] for r in selected} == set(LANGS[1:]), 'Primary inventory drift')
        return selected
    neg = read(root / 'results/tb3c-r1/summary.json')
    ref = read(root / 'results/tb2-r1/summary.json')
    require(sum(r['passed'] for r in ref.values()) == sum(r['total'] for r in ref.values()) == 183, 'TB2 incomplete')
    require(read(root / 'results/tb3b-r1/summary.json')['passed'] == 890, 'Comparator evidence incomplete')
    require(read(root / 'results/tb3a-triad-r1/summary.json')['passed'] == 178, 'TRIAD runtime evidence incomplete')
    require(all(neg[k] == v for k, v in dict(configurations=42, detected=42, probes=978, matched=978, confirmed_mismatches=714, failed=0, blocked=0).items()), 'Mutation evidence incomplete')
    return dict(version=VERSION, scope='internal engineering baseline; no academic publication approval',
                original=dict(run=str(old.relative_to(root)), measurements=len(oldrows), comparisons=len(oldcomps),
                              shared=shared(oldrows, ('typed_shared', 'runtime_shared')), primary=primary(oldcomps)),
                amended=dict(run=RUN, measurements=len(rows), comparisons=len(comps), token_inventory=len(tokens['counts']),
                             shared=shared(rows, ('typed_shared', 'runtime_shared', 'runtime_conservative_shared', 'physical_shared')), primary=primary(comps)),
                evidence=dict(reference=183, runtime=1068, mutations=42, mutant_probes=978, mutant_mismatches=714, mutant_unaffected=264),
                static_review=read(new / 'static-review.json'),
                recorded_revisions=dict(reference=read(root / 'TB2D/tb2d-lock.json')['compiler_revision'],
                                        host_runtime=read(root / 'results/tb3a-triad-r1/environment.json')['commit']['stdout'].strip(),
                                        mutation=read(root / 'results/tb3c-r1/environment.json')['commit']['stdout'].strip()),
                frontend_source_hashes=tokens['adapter_hashes'])


def verify():
    lock = read(HERE / 'baseline-lock.json')
    require(lock['version'] == VERSION, 'Wrong baseline version')
    for rel, expected in lock['package'].items():
        require(sha(HERE / rel) == expected, 'Freeze package drift: ' + rel)
    for rel, expected in lock['historical_files'].items():
        require(sha(ROOT / rel) == expected, 'Frozen evidence drift: ' + rel)
    for rel, expected in lock['run_inventories'].items():
        actual = sorted(str(p.relative_to(ROOT)) for p in (ROOT / rel).rglob('*') if p.is_file())
        require(actual == expected, 'Frozen run inventory drift: ' + rel)
    subprocess.run([sys.executable, '-B', str(ROOT / 'TB4R2A/run_tb4r2a.py'), '--verify-run', str(ROOT / RUN)], cwd=REPO, check=True)
    actual = summary(ROOT)
    require(actual == read(HERE / 'baseline-summary.json'), 'Baseline summary drift')
    print(f'{VERSION}: {len(lock["historical_files"])} pinned historical files; original and amended archives verified.', flush=True)
    print('Internal engineering baseline only; no publication approval, no new execution evidence.', flush=True)
    return lock, actual


def git(*args, check=True):
    return subprocess.run(['git', '-C', str(REPO), *args], check=check, stdout=subprocess.PIPE, stderr=subprocess.PIPE)


def git_text(*args):
    return git(*args).stdout.decode('utf-8').strip()


def capture_checkout(out, lock, baseline):
    require(Path(git_text('rev-parse', '--show-toplevel')).resolve() == REPO, 'Not the expected repository root')
    require(not git('status', '--porcelain=v1', '--untracked-files=all').stdout, 'Commit or otherwise resolve all nonignored changes before capturing the pre-IO1 checkout')
    head = git_text('rev-parse', 'HEAD')
    tree = git_text('rev-parse', 'HEAD^{tree}')
    tracked = set(git('ls-files', '-z').stdout.decode('utf-8').split('\0'))
    frozen = [str((ROOT / rel).relative_to(REPO)) for rel in lock['historical_files']]
    frozen += [str(p.relative_to(REPO)) for p in HERE.iterdir() if p.is_file()]
    require(all(p in tracked for p in frozen), 'Commit all pinned files and freeze package before anchoring')
    adapter_sources = {}
    binaries = {}
    for rel, expected in baseline['frontend_source_hashes'].items():
        p = REPO / rel
        if p.suffix == '.dll':
            actual = sha(p) if p.is_file() else None
            binaries[rel] = dict(archived=expected, current=actual, match=actual == expected)
        else:
            require(rel in tracked and p.is_file() and sha(p) == expected, 'Frontend source drift/missing: ' + rel)
            adapter_sources[rel] = expected
    historical_diffs = {}
    for name, rev in baseline['recorded_revisions'].items():
        available = git('cat-file', '-e', rev + '^{commit}', check=False).returncode == 0
        historical_diffs[name] = dict(revision=rev, available=available,
            changed_src_tools_tests=git_text('diff', '--name-only', rev, head, '--', 'src', 'tools', 'tests').splitlines() if available else None)
    anchor = dict(version=VERSION, baseline_lock_sha256=sha(HERE / 'baseline-lock.json'),
                  commit=head, tree=tree, clean_nonignored_worktree=True,
                  frontend_source_hashes=adapter_sources, optional_binary_observations=binaries,
                  historical_revision_comparison=historical_diffs,
                  note='Git checkout anchor, not a fresh runtime/compiler attestation. Review any source differences before IO1; compiler binaries may differ by rebuild. Fresh regression execution required separately.')
    require(git_text('rev-parse', 'HEAD') == head and not git('status', '--porcelain=v1', '--untracked-files=all').stdout, 'Checkout changed during capture')
    save_new(out, anchor)
    print('Captured pre-IO1 Git commit:', head)
    print('Review historical_revision_comparison and keep the anchor committed. This does not attest binary identity.')


def main():
    p = argparse.ArgumentParser(description=__doc__)
    g = p.add_mutually_exclusive_group(required=True)
    g.add_argument('--verify', action='store_true')
    g.add_argument('--capture-checkout', action='store_true')
    p.add_argument('--out', type=Path)
    args = p.parse_args()
    require(bool(args.out) == args.capture_checkout, '--out is required only with --capture-checkout')
    lock, baseline = verify()
    if args.capture_checkout:
        capture_checkout(args.out.resolve(), lock, baseline)


if __name__ == '__main__':
    try:
        main()
    except (ValueError, OSError, KeyError, TypeError, subprocess.SubprocessError) as exc:
        sys.exit('TB4R2C: ' + str(exc))
