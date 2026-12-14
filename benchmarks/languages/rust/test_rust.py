import csv
import json
import tempfile
import unittest
from pathlib import Path
from run import HERE, MANIFEST, PILOT, cases, check_run, expected, program, sha, shutil, strip_imports, token_counts

BASE = HERE / 'baseline'
RUSTC = shutil.which('rustc')


class Baseline(unittest.TestCase):
    def test_inventory(self):
        self.assertEqual(tuple(c['id'] for c in cases()[:5]), PILOT)
        self.assertEqual(len({c['lesson'] for c in cases()}), 14)
        self.assertEqual(sum(expected(c)[0] for c in cases()), 2)

    def test_snapshot(self):
        report = json.loads((BASE / 'verification.json').read_text())
        self.assertEqual(report['manifest_sha256'], sha(MANIFEST.read_bytes()))
        self.assertEqual(len(report['cases']), 47)
        with (BASE / 'metrics.csv').open() as stream:
            rows = {(r['case_id'],r['view']):r for r in csv.DictReader(stream)}
        self.assertEqual(len(rows), 94)
        for c, actual in zip(cases(), report['cases']):
            self.assertEqual(c['id'], actual['id'])
            self.assertEqual(actual['status'], 'pass')
            self.assertEqual(actual['build_status'], 0)
            self.assertEqual((actual['exit'],actual['stdout'],actual['stderr']),expected(c))
            src = program(c)
            self.assertEqual(src.encode(),(BASE / actual['path']).read_bytes())
            self.assertEqual(sha(src.encode()),actual['sha256'])
            for view, text in [('full',src),('no_imports',strip_imports(src))]:
                row = rows[c['id'],view]
                self.assertEqual(row['sha256'],actual['sha256'])
                self.assertEqual(int(row['lines']),sum(bool(s.strip()) for s in text.splitlines()))
                self.assertEqual(int(row['characters']),len(text.replace('\n','')))
                self.assertEqual(int(row['non_whitespace_characters']),len(''.join(text.split())))
                self.assertGreater(int(row['tokens']),0)

    def test_no_oracle_in_source(self):
        for c in cases():
            self.assertEqual(program(c),program(dict(c,expected=None)))


@unittest.skipUnless(RUSTC, 'requires rustc')
class RustChecks(unittest.TestCase):
    def probe(self, case, source):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / 'probe.rs'
            path.write_text(source,encoding='utf8')
            result = check_run(case, Path('probe.rs'), RUSTC, Path(temp))
            self.assertEqual(result['status'],'pass', result)

    def test_token_adapter(self):
        with tempfile.TemporaryDirectory() as temp:
            self.assertEqual(token_counts(RUSTC,Path(temp),['a.cmp(&b)', '0..=2']),[7,5])

    def test_partitions(self):
        for c in cases():
            if not c['id'].startswith('quicksort/'):
                continue
            source = program(c).replace('    if left - lo', '''    assert!(a[lo..left].iter().all(|&v| v < pivot));
    assert!(left < right && a[left..right].iter().all(|&v| v == pivot));
    assert!(a[right..hi].iter().all(|&v| v > pivot));
    if left - lo''')
            self.assertIn('assert!',source)
            self.assertEqual(c['expected']['value']['printed'],sorted(c['inputs'][0]))
            self.probe(c,source)

    def test_tree_paths(self):
        paths = {'ca':[(1,0),(2,1)], 'cat':[(1,0),(2,1),(3,2)],
                 'car':[(1,0),(2,1),(3,2),(4,2)], 'dog':[(1,0),(5,0),(6,1),(7,2)],
                 'can':[(1,0),(2,1),(3,2),(4,2)]}
        for c in cases():
            if not c['id'].startswith('ternary-tree/'):
                continue
            route = paths[c['inputs'][0]]
            s = program(c).replace('    while node', '    let mut path = Vec::new();\n    while node')
            s = s.replace('        match key','        path.push((node, i));\n        match key')
            s = s.replace('println!',f'assert_eq!(path, {route}); println!')
            self.assertEqual(s.count('assert_eq!'),2)
            self.probe(c,s)

    def test_band_edges_and_extremes(self):
        for a,b,t in [(0,0,0),(1,0,0),(-265720,265720,265720),(265720,-265720,265720)]:
            c = dict(id='reaction-direction/probe',inputs=[a,b,t],
                     expected={'status':'ok','value':(a>b+t)-(a<b-t)})
            self.probe(c,program(c))


if __name__ == '__main__':
    unittest.main()
