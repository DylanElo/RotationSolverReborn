import json
import unittest

from dmu_gate import EXPECTED, summary
from replay_gate import ReplayError


class DmuGateTests(unittest.TestCase):
    def rows(self):
        return [{'scenario': case, 'seed': seed, 'phases': [{}] * 5,
                 'transitions': [{}], 'wildfires': [{}],
                 'casts': [{'Time': 1, 'Action': 'Drill'}],
                 'applications': [{'Time': 2, 'Action': 'Drill', 'Applied': True}]}
                for case, seed in EXPECTED]

    def output(self, rows):
        return '\n'.join('DMU_REPLAY ' + json.dumps(r) for r in rows)

    def test_missing_seed_fails(self):
        with self.assertRaises(ReplayError):
            summary(self.output(self.rows()[:-1]))

    def test_duplicate_seed_fails(self):
        rows = self.rows()
        rows[-1] = rows[-2]
        with self.assertRaises(ReplayError):
            summary(self.output(rows))

    def test_missing_phase_fails(self):
        rows = self.rows()
        rows[0]['phases'].pop()
        with self.assertRaises(ReplayError):
            summary(self.output(rows))

    def test_changed_cast_and_application_change_hashes(self):
        rows = self.rows()
        before = summary(self.output(rows))['nominal/0']
        rows[0]['casts'][0]['Action'] = 'AirAnchor'
        rows[0]['applications'][0]['Applied'] = False
        after = summary(self.output(rows))['nominal/0']
        self.assertNotEqual(before['castSha256'], after['castSha256'])
        self.assertNotEqual(before['applicationSha256'], after['applicationSha256'])
        self.assertEqual(before['castCount'], after['castCount'])
        self.assertEqual(before['applicationCount'], after['applicationCount'])


if __name__ == '__main__':
    unittest.main()
