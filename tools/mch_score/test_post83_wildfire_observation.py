"""Anonymized post-#83 ACT effect/status observations; no native request clock join."""
from test_wildfire_evidence_boundaries import event, score
import unittest


# Actual relative effect and stack-observation offsets, not server deadlines.
# Explicit terminal removal stack 05 in both cases.
# Synthetic actor/packet identifiers stand for distinct observed identities;
# damage amounts are positive placeholders, not real payload magnitude.
CASES = (
    ("A", .625, (1.384, 3.844, 5.317, 6.791, 8.264, 9.784),
     (2.413, 4.692, 6.165, 7.639, 9.114), 10.589),
    ("B", .628, (1.790, 4.295, 5.816, 7.379, 8.899, 10.509),
     (2.819, 5.145, 6.664, 8.228, 9.748), 10.598),
)


def observations(case, *, terminal=True):
    _, applied, landed, credited, end = case
    effects = [
        event(t, "Full Metal Field" if i == 0 else "Blazing Shot",
              "damage", packetID=i + 1, amount=100)
        for i, t in enumerate(landed)
    ]
    stacks = [event(t, "Wildfire", "applydebuffstack", stack=i + 1)
              for i, t in enumerate(credited)]
    return [
        event(0, "Wildfire"),
        event(applied, "Wildfire", "applydebuff", duration=10000, stack=0),
        *effects, *stacks,
        event(end, "Wildfire", "removedebuff", **({"stack": 5} if terminal else {})),
        # Outcome-classifier control: positive detonation row with placeholder
        # amount/time at the observed removal; not an exact detonation packet.
        event(end, "Wildfire", "damage", amount=999),
    ]


class Post83WildfireObservation(unittest.TestCase):
    def test_both_terminal_five_despite_six_landed_same_target(self):
        for case in CASES:
            with self.subTest(case=case[0]):
                r = score(observations(case))
                self.assertEqual((r["landed_hits"], r["packet_identified_hits"],
                                  r["hits"], r["status_stack_lower_bound"],
                                  r["terminal_stack_count"], r["evidence"], r["outcome"]),
                                 (6, 6, 5, 5, 5, "terminal_status_credit", "partial"))
                self.assertEqual(r["timing_evidence"], "status")
                self.assertAlmostEqual(r["start"], case[1])
                self.assertAlmostEqual(r["end"], case[4])

    def test_without_terminal_observation_reconstruction_is_not_six_confirmed_credits(self):
        for case in CASES:
            with self.subTest(case=case[0]):
                r = score(observations(case, terminal=False))
                self.assertEqual((r["landed_hits"], r["hits"], r["terminal_stack_count"],
                                  r["status_stack_lower_bound"], r["evidence"]),
                                 (6, 6, None, 5, "landed_damage_reconstruction"))

    def test_synthetic_unconfirmed_damage_row_does_not_become_seventh_hit_or_credit(self):
        # Explicit MUTATION, not the actual B unmatched native request: these
        # normalized event rows are a separate damage-evidence boundary.
        # Never put a request-clock timestamp on the ACT observation timeline.
        for case in CASES:
            with self.subTest(case=case[0]):
                extra = event(case[2][0] - .1, "Full Metal Field",
                              "unconfirmed_damage", packetID=99, amount=100)
                r = score(observations(case) + [extra])
                self.assertEqual((r["unconfirmed_hits"], r["landed_hits"],
                                  r["hits"], r["terminal_stack_count"],
                                  r["evidence"], r["outcome"]),
                                 (1, 6, 5, 5, "terminal_status_credit", "partial"))


if __name__ == "__main__":
    unittest.main()
