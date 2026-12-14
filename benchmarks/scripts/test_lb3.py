import json
import shutil
import tempfile
import unittest
from pathlib import Path

from lb3 import RESULTS, verify
from suite import cases, matches


class SwiftSnapshot(unittest.TestCase):
    def test_counts(self):
        runs, rows = verify()
        self.assertEqual(len(runs), 235)
        self.assertEqual(len(rows), 470)
        self.assertEqual({r['case_id'] for r in runs if r['language']=='swift' and r['exit']},
                         {'width/3','lazy/3'})

    def test_wrong_results(self):
        case = {c['id']:c for c in cases()}
        self.assertFalse(matches(case['strings/4'],'swift',0,'B\n',''))
        self.assertFalse(matches(case['width/3'],'swift',1,'','other\n'))
        self.assertFalse(matches(case['lazy/3'],'swift',0,'','Overflow\n'))

    def test_reject_changes(self):
        for name in ('swift-runs.json','swift-tokens.json'):
            with self.subTest(name=name), tempfile.TemporaryDirectory() as tmp:
                folder = Path(tmp)
                shutil.copytree(RESULTS,folder,dirs_exist_ok=True)
                path = folder/name
                data = json.loads(path.read_text())
                if name=='swift-runs.json':
                    data[0]['stdout']='wrong'
                else:
                    data[0].pop()
                path.write_text(json.dumps(data))
                with self.assertRaises(ValueError):
                    verify(folder)
