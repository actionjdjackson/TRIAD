import json
import shutil
import tempfile
import unittest
from pathlib import Path

from export_website import GUIDE, RESULTS, render, export


class WebsiteTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.out = Path(directory.name)

    def test_snapshot(self):
        assets = render()
        self.assertEqual(set(assets), {'examples.js', 'cpp.js', 'python.js', 'rust.js', 'swift.js', 'julia.js', 'metrics.js', 'benchmark-summary.csv', 'benchmark-source-metrics.csv', 'benchmark-methodology.md'})
        self.assertNotIn('Traceback', assets['python.js'])
        metrics = json.loads(assets['metrics.js'].split(' = ')[1].rstrip(';\n'))
        rows = [case for group in metrics.values() for case in group]
        self.assertEqual(len(rows), 47)
        self.assertTrue(all(len(row) == 6 for row in rows))
        self.assertEqual([sum(row[i][0][2] for row in rows) for i in range(6)],
                         [7525, 9973, 5413, 8416, 6847, 5646])
        self.assertNotIn('Stacktrace', assets['julia.js'])
        self.assertEqual([sum(row[i][0][0] for row in rows) for i in range(6)],
                         [528, 556, 327, 532, 418, 388])

    def test_check_only(self):
        export(self.out)
        export(self.out, check=True)
        rust = self.out/'rust.js'
        rust.write_text('stale')
        with self.assertRaisesRegex(ValueError, 'rust.js'):
            export(self.out, check=True)
        self.assertEqual(rust.read_text(), 'stale')

    def test_reordered_preset(self):
        lessons = json.loads(GUIDE.read_text())
        lessons[0]['cases'].reverse()
        guide = self.out/'guide.json'
        guide.write_text(json.dumps(lessons))
        with self.assertRaisesRegex(ValueError, 'Preset mismatch'):
            render(guide=guide)

    def test_changed_counts(self):
        shutil.copytree(RESULTS, self.out, dirs_exist_ok=True)
        csv = self.out/'source-metrics.csv'
        csv.write_text((RESULTS/csv.name).read_text().replace(',full,4,', ',full,5,', 1))
        with self.assertRaisesRegex(ValueError, 'changed measurement'):
            render(self.out)
