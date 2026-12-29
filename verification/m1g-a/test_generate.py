from collections import Counter
from pathlib import Path
import unittest

from generate import fixture, Model


class ProcessorOracleTests(unittest.TestCase):
    def test_fixture_and_mandatory_transitions(self):
        rows = list(fixture())
        self.assertEqual(1600,len(rows))
        self.assertEqual(Counter({"Success":798,"PrivilegeViolation":287,
            "ContextStopped":178,"InvalidSystemCall":126,"InvalidProgramCounter":115,
            "AccessDenied":34,"InvalidOpcode":33,"VmInstructionLimit":20,"NoContext":9}),
            Counter(row[5] for row in rows))
        text = "".join("\t".join(map(str,row))+"\n" for row in rows)
        self.assertEqual(Path(__file__).with_name("vectors.tsv").read_text(),text)
        self.assertEqual("PrivilegeViolation",rows[17][5])  # old frame cannot return second caller
        self.assertEqual("VmInstructionLimit",rows[39][5])
        self.assertEqual("InvalidProgramCounter",rows[40][5])  # no skipped unattempted instruction
        self.assertEqual("Success",rows[43][5])

    def test_cancel_does_not_touch_other_context(self):
        m = Model()
        m.apply("schedule",1,0)
        m.apply("enter",0,0)
        other = m.contexts[2].copy()
        m.apply("restart",1,0)
        self.assertEqual(other,m.contexts[2])
        self.assertEqual("NoContext",m.apply("complete",1,0))
        self.assertEqual("Success",m.apply("schedule",2,0))
        self.assertEqual("Success",m.apply("enter",0,0))
        self.assertEqual("PrivilegeViolation",m.apply("complete",1,0))
        self.assertEqual(0,m.contexts[2]["regs"][0])
        self.assertEqual(0,m.contexts[2]["pc"])
