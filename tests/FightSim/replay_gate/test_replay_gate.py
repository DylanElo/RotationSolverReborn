import unittest
import copy
from replay_gate import summarize, compare, ReplayError


def output(action='Drill', seed=0):
    import json
    data = dict(seed=seed,total=123.4,phase=[100.1],byAction={action:100.1},casts=[
        dict(time=1.0,action=action,target='1',damage=100.1),
        dict(time=1.1,action='NOTE diagnostic',target=None,damage=0)],
        applications=[dict(Time=1.1,Action=action,Target='1',Damage=100.1,RequestedDamage=100.1,CastIndex=0,Applied=True)])
    return 'SEED '+json.dumps(data)+'\nREFERENCE '+json.dumps(dict(total=123.4,phase=[100.]))+'\n'

class ReplayGateTests(unittest.TestCase):
    def test_changed_action_is_detected_even_at_same_damage(self):
        before=summarize(output(),[0]); after=summarize(output('AirAnchor'),[0])
        self.assertNotEqual(before,after)
        self.assertTrue(compare({'case':before},{'case':after}))
    def test_diagnostic_text_is_not_semantic(self):
        self.assertEqual(summarize(output(),[0]),summarize(output().replace('NOTE diagnostic','NOTE other'),[0]))
    def test_missing_seed_fails(self):
        with self.assertRaises(ReplayError): summarize(output(),[0,1])
    def test_missing_reference_fails(self):
        with self.assertRaises(ReplayError): summarize(output().split('REFERENCE')[0],[0])
    def test_empty_case_fails(self):
        self.assertTrue(compare({'case':summarize(output(),[0])},{}))
    def test_application_change_is_detected(self):
        self.assertNotEqual(summarize(output(),[0]),summarize(output().replace('"Applied": true','"Applied": false'),[0]))
    def test_input_reference_change_is_detected(self):
        self.assertNotEqual(summarize(output(),[0]),summarize(output().replace('"total": 123.4, "phase": [100.0]','"total": 124.4, "phase": [100.0]'),[0]))

if __name__ == '__main__': unittest.main()
