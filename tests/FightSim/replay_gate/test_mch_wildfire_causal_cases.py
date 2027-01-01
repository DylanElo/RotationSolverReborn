"""Frozen observational fixtures; never run a game or infer server acceptance from CanUse."""
import collections
import json
from pathlib import Path
import unittest

FIXTURE = Path(__file__).with_name("mch-wildfire-causal-v1.json")
WEAPONSKILLS = {
    "Full Metal Field", "Blazing Shot", "Heat Blast", "Auto Crossbow", "Drill",
    "Air Anchor", "Hot Shot", "Chain Saw", "Excavator", "Heated Split Shot",
    "Heated Slug Shot", "Heated Clean Shot", "Split Shot", "Slug Shot",
    "Clean Shot", "Scattergun", "Spread Shot", "Bioblaster",
}
CASES = json.loads(FIXTURE.read_text(encoding="utf-8"))["cases"]


def removal(case):
    """Expiry/removal is an observed status row, not a fixed timestamp from button press."""
    removed, = (e for e in case["wildfire_target_status_ms"] if e[1] == "remove")
    return removed[0], removed[2]


def credits(case):
    return [(t, n) for t, kind, n in case["wildfire_target_status_ms"] if kind == "status" and n > 0]


def victim_effects(case):
    # One weapon skill at a time even when its area also hits another actor. Do not count an
    # effect on the other actor or a self/party ability as a weapon skill on the WF victim.
    return [(t, action) for t, action, target in case["effects_ms"]
            if t >= 0 and action in WEAPONSKILLS and target == "victim"]


def action_times(case, action):
    return [t for t, name, _ in case["effects_ms"] if name == action]


class WildfireCausalEvidence(unittest.TestCase):
    def test_frozen_corpus_scope(self):
        self.assertEqual(len(CASES), 30)
        self.assertEqual(len({c["case_id"] for c in CASES}), 30)
        self.assertEqual(collections.Counter(c["encounter"] for c in CASES),
                         {"M9S": 5, "M10S": 11, "FRU": 14})
        self.assertEqual(collections.Counter(c["family"] for c in CASES), {
            "six_credit_control": 21, "post_field_optional_weave": 4,
            "mandatory_utility_before_hypercharge": 1, "running_hypercharge_entry": 1,
            "nominal_order_credit_miss": 3,
        })

    def test_actual_target_credits_and_controls(self):
        for case in CASES:
            with self.subTest(case=case["case_id"]):
                end, stacks = removal(case)
                credited = credits(case)
                self.assertEqual([n for _, n in credited], list(range(1, stacks + 1)))
                self.assertEqual(case["wildfire_target_status_ms"][0][2], 0)
                self.assertEqual(action_times(case, "Wildfire").count(0), 1)
                self.assertTrue(all(0 < t < end for t, _ in credited))
                self.assertEqual(stacks, 6 if case["family"] == "six_credit_control" else 5)
                effects = victim_effects(case)
                self.assertGreaterEqual(len(effects), stacks)
                self.assertTrue(all(t < credited[i][0] for i, (t, _) in enumerate(effects[:stacks])))

    def test_effect_count_is_not_target_credit_count(self):
        # Six actual failed cases have six matching weapon-skill effects before the observed
        # removal but only five status credits. Never replace this oracle with hit/cast count.
        false_sixes = []
        for case in CASES:
            end, stacks = removal(case)
            effects = sum(t < end for t, _ in victim_effects(case))
            if stacks == 5 and effects >= 6:
                false_sixes.append(case["case_id"])
        self.assertEqual(false_sixes, ["m9s-01", "m10s-06", "m10s-10", "fru-01", "fru-12", "fru-13"])

    def test_observational_credit_deadline_sensitivity(self):
        # For six-credit controls only, pair the first six victim effects with their monotonic
        # observed status increments. These are log intervals, not a native server delay law.
        lags = collections.defaultdict(list)
        for case in CASES:
            if case["family"] != "six_credit_control":
                continue
            for (hit, action), (credit, _) in zip(victim_effects(case), credits(case)):
                lags[action].append(credit - hit)
        self.assertEqual((len(lags["Blazing Shot"]), min(lags["Blazing Shot"]), max(lags["Blazing Shot"])),
                         (104, 842, 851))
        self.assertEqual((len(lags["Full Metal Field"]), min(lags["Full Metal Field"]), max(lags["Full Metal Field"])),
                         (20, 1021, 1029))
        # Only one Drill control, so its 1162ms interval is NOT a confidence bound.
        self.assertEqual(lags["Drill"], [1162])
        for case in CASES:
            if removal(case)[1] == 6:
                continue
            t, action = victim_effects(case)[5]
            with self.subTest(case=case["case_id"], sixth_action=action):
                # Even the fastest recorded same-action control lag puts the sixth predicted
                # status credit after removal. A sensitivity check, not reconstructed damage.
                self.assertGreater(t + min(lags[action]), removal(case)[0])
        # This guards against replacing near-boundary cases with a very late synthetic final hit.
        self.assertEqual([min(lags["Blazing Shot"]) + victim_effects(c)[5][0] - removal(c)[0]
                          for c in CASES if c["family"] == "nominal_order_credit_miss"], [37, 81, 81])

    def test_native_receipt_case_and_two_slot_prefix(self):
        observed = [c for c in CASES if c["native_evidence"] == "sequenced_request_plus_effect_and_selection"]
        self.assertEqual(len(observed), 1, "do not invent native acceptance evidence for effect-only historical cases")
        case = observed[0]
        self.assertEqual(case["case_id"], "m9s-01")
        r = case["receipt_handoff_ms"]
        self.assertEqual([r[k] - r["accepted"] for k in ("effect", "choice", "status_visible")], [271, 511, 895])
        self.assertEqual((r["chosen"], r["alternative_eligible"]), ("Reassemble", "Hypercharge"))
        prior, next_epoch = case["observed_weave_epochs"]
        for epoch in (prior, next_epoch):
            self.assertEqual([r["slot"] for r in epoch["accepted_slots"]], [1, 2])
            self.assertTrue(all(r["ms"] > epoch["effect_ms"] for r in epoch["accepted_slots"]))
        self.assertEqual([(r["action"], r["owner"]) for r in prior["accepted_slots"]],
                         [("Tactician", "external_utility"), ("Barrel Stabilizer", "rotation")])
        self.assertEqual(next_epoch["opened_by"], "Full Metal Field")
        self.assertLess(prior["accepted_slots"][-1]["ms"], next_epoch["effect_ms"])
        self.assertEqual([r["action"] for r in next_epoch["accepted_slots"]], ["Wildfire", "Reassemble"])
        # Only replace the second optional choice in the newly opened epoch. Never discard
        # prior external mitigation or pretend a third weave was legal. This assertion says
        # nothing about subsequent Blazing Shot timing or six server credits.
        alternative = [dict(r) for r in next_epoch["accepted_slots"]]
        alternative[1]["action"] = r["alternative_eligible"]
        self.assertEqual([a["slot"] for a in alternative], [1, 2])
        self.assertEqual([a["action"] for a in alternative], ["Wildfire", "Hypercharge"])

    def test_failure_families_are_not_one_selector_bug(self):
        for c in CASES:
            family = c["family"]
            if family == "six_credit_control":
                continue
            with self.subTest(case=c["case_id"]):
                hc = min((t for t in action_times(c, "Hypercharge") if t >= 0), default=10**6)
                fmf = action_times(c, "Full Metal Field")
                ra = action_times(c, "Reassemble")
                if family == "post_field_optional_weave":
                    self.assertTrue(any(t < 0 for t in fmf))
                    self.assertTrue(any(0 < t < hc for t in ra))
                    self.assertTrue(any(0 < t < hc for t in action_times(c, "Drill")))
                elif family == "running_hypercharge_entry":
                    self.assertTrue(any(-1500 < t < 0 for t in action_times(c, "Hypercharge")))
                    self.assertGreater(min(t for t in fmf if t > 0), victim_effects(c)[0][0])
                elif family == "mandatory_utility_before_hypercharge":
                    self.assertTrue(any(min(t for t in fmf if t > 0) < t < hc for t in
                                        action_times(c, "Tactician")))
                else:
                    self.assertGreater(hc, min(t for t in fmf if t > 0))
                    self.assertLess(hc, min(t for t in action_times(c, "Blazing Shot") if t > 0))
                    self.assertFalse(any(0 < t < hc for t in ra))


if __name__ == "__main__":
    unittest.main()
