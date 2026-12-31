import unittest
from vpr_gate import compare_vpr
class VprGateTests(unittest.TestCase):
    def test_missing_fight_fails(self):
        self.assertTrue(compare_vpr({'fru':{'actions':1}},{}))
    def test_equal_counts_different_trace_fails(self):
        self.assertTrue(compare_vpr({'fru':{'actions':1,'traceSha256':'a'}},{'fru':{'actions':1,'traceSha256':'b'}}))
    def test_resource_change_fails(self):
        self.assertTrue(compare_vpr({'fru':{'summary':{'overcapGauge':0}}},{'fru':{'summary':{'overcapGauge':10}}}))
    def test_identical_result_passes(self):
        self.assertFalse(compare_vpr({'fru':{'actions':1}},{'fru':{'actions':1}}))
