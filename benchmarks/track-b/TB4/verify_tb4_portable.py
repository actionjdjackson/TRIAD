#!/usr/bin/env python3
"""Supplemental TB4 v1.0 candidate verifier; does not modify original locks.
Run from repository root: python3 -B verify_tb4_portable.py [--run PATH]
Only libm-derived geometric means / leave-one-out bounds may differ by <= 1 ULP.
All source, evidence, hash, inventory, integer and other ratio checks stay exact.
"""
import argparse
import importlib.util
import math
from pathlib import Path
import sys


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--repo', type=Path, default=Path.cwd())
    parser.add_argument('--run', type=Path, default=Path('benchmarks/track-b/results/tb4-full-r1'))
    args = parser.parse_args()
    sys.dont_write_bytecode = True
    repo = args.repo.resolve()
    run = (repo / args.run).resolve()
    spec = importlib.util.spec_from_file_location('tb4_frozen', repo / 'benchmarks/track-b/TB4/run_tb4.py')
    tb4 = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(tb4)
    manifest, static = tb4.prior()
    items = list(tb4.selections(manifest))
    recorded = tb4.read(run / 'comparisons.json')
    summarize = tb4.summarize
    deviations = []

    def checked_summary(rows):
        computed = summarize(rows)
        tb4.require(len(computed) == len(recorded), 'Comparison inventory drift')
        for i, (a, b) in enumerate(zip(computed, recorded)):
            tb4.require(a.keys() == b.keys(), f'Comparison fields drift at row {i}')
            for field, actual in a.items():
                expected = b[field]
                if actual == expected:
                    continue
                ok = (field in {'geomean', 'leave_one_out_min', 'leave_one_out_max'}
                      and type(actual) is type(expected) is float
                      and math.isfinite(actual) and math.isfinite(expected)
                      and abs(actual - expected) <= max(math.ulp(actual), math.ulp(expected)))
                tb4.require(ok, f'Comparison drift at row {i}, {field}: {actual!r} != {expected!r}')
                deviations.append((i, field, actual, expected))
        # Original verify checks the archive lock and all other records exactly.
        # Returning the archived summary is permitted only after the field-by-field check.
        return recorded

    tb4.summarize = checked_summary
    try:
        tb4.verify(run, items, static)
    finally:
        tb4.summarize = summarize
    print(f'Portable audit: {len(recorded)} comparison rows checked; {len(deviations)} one-ULP deviations.')
    for d in deviations:
        print('  Row %d %s: computed %.17g; recorded %.17g' % d)
    print('Candidate only; no source accounting or publication approval changed.')


if __name__ == '__main__':
    try:
        main()
    except (ValueError, OSError, KeyError, RuntimeError, TypeError) as exc:
        sys.exit('Portable TB4 audit: ' + str(exc))
