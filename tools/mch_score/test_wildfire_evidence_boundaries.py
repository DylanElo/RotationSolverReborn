"""Independent normalized-event controls, not native or live credit inference."""
import unittest

from outcome_checks import analyse_outcomes


def event(t, name, kind="cast", source=1, target=10, **extra):
    return {"timestamp": t, "ability": {"name": name}, "type": kind,
            "sourceID": source, "targetID": target, **extra}


STREAMS = dict(damage=True, statuses=True, pets=True, deaths=True)


def score(events):
    return analyse_outcomes(events, 60, 1, availability=STREAMS)["wildfires"][0]


def packet_hits(n, target=10):
    return [event(1+i, "Blazing Shot", "damage", target=target, amount=100, packetID=i+1) for i in range(n)]


class WildfireEvidenceBoundaries(unittest.TestCase):
    def test_equal_unknown_targets_do_not_establish_carrier_identity(self):
        for unknown in (None, 0, -1, True, 0xE0000000):
            with self.subTest(unknown=unknown):
                events = [event(0, "Wildfire", target=unknown), *packet_hits(6, target=unknown),
                          event(10, "Wildfire", "removedebuff", target=unknown, stack=6),
                          event(10, "Wildfire", "damage", target=unknown, amount=999)]
                r = score(events)
                self.assertEqual((r["hits"], r["damage"], r["terminal_stack_count"], r["outcome"], r["evidence"]),
                                 (None, None, None, "unknown", "carrier_identity_unavailable"))
                self.assertEqual(r["landed_hits"], 0)
                self.assertFalse(r["carrier_identity_known"])

    def test_missing_packet_identity_cannot_turn_five_into_six(self):
        hits = packet_hits(5)
        # May be a duplicate of the fifth landed hit: without a packet identity and
        # no exact cast association, its distinct physical identity is unknown.
        copy_without_packet = dict(hits[-1])
        copy_without_packet.pop("packetID")
        copy_without_packet["timestamp"] += .01
        events = [event(0, "Wildfire"), *hits, copy_without_packet,
                  event(10, "Wildfire", "damage", amount=999)]
        result = score(events)
        self.assertEqual((result["outcome"], result["evidence"]), ("unknown", "landed_damage_identity_ambiguous"))
        self.assertEqual(result["packet_identified_hits"], 5)
        self.assertEqual(result["unbound_landed_hits"], 1)
        self.assertEqual(result["landed_hits"], 6)  # retained heuristic diagnostic, not proof of six distinct occurrences
        self.assertIsNone(result["terminal_stack_count"])

    def test_packet_identity_control_with_repeated_packets_and_unbound_extra_row(self):
        hits = packet_hits(6)
        events = [event(0, "Wildfire"), *hits, dict(hits[-1]),
                  event(6.01, "Blazing Shot", "damage", amount=100),
                  event(10, "Wildfire", "damage", amount=999)]
        result = score(events)
        self.assertEqual((result["hits"], result["outcome"], result["evidence"]),
                         (6, "complete", "landed_damage_reconstruction"))
        self.assertEqual((result["packet_identified_hits"], result["landed_hits"]), (6, 7))
        self.assertIsNone(result["terminal_stack_count"])
        self.assertTrue(result["carrier_identity_known"])

    def test_terminal_or_observed_max_status_is_independent_of_missing_damage_identity(self):
        events = [event(0, "Wildfire"), *packet_hits(5),
                  event(5.01, "Blazing Shot", "damage", amount=100), event(10, "Wildfire", "damage", amount=999)]
        for kind, count, expected_outcome, expected_label in (
                ("removedebuff", 5, "partial", "terminal_status_credit"),
                ("applydebuffstack", 6, "complete", "observed_maximum_status_credit")):
            with self.subTest(kind=kind):
                result = score(events + [event(9.9, "Wildfire", kind, stack=count)])
                self.assertEqual((result["hits"], result["outcome"], result["evidence"]),
                                 (count, expected_outcome, expected_label))
                self.assertEqual(result["landed_hits"], 6)

    def test_delayed_visible_removal_does_not_override_terminal_credit(self):
        # Anonymous relative effect observations, not request/selector times.
        # Six landed effects precede the observed removal, yet terminal credit is five.
        effects = [event(t, "Full Metal Field" if i == 0 else "Blazing Shot", "damage",
                         packetID=i + 1, amount=100)
                   for i, t in enumerate((1.839, 4.237, 5.869, 7.261, 8.709, 10.365))]
        observed = [event(0, "Wildfire"), event(.676, "Wildfire", "applydebuff"),
                    *effects, event(9.693, "Wildfire", "applydebuffstack", stack=5),
                    event(10.613, "Wildfire", "damage", amount=999)]
        terminal = score(observed + [event(10.613, "Wildfire", "removedebuff", stack=5)])
        self.assertEqual((terminal["landed_hits"], terminal["hits"], terminal["evidence"],
                          terminal["terminal_stack_count"], terminal["outcome"]),
                         (6, 5, "terminal_status_credit", 5, "partial"))
        # Without the independent terminal stack, the score is reconstruction only,
        # not six confirmed credits. A missing terminal update must not be invented.
        unconfirmed = score(observed + [event(10.613, "Wildfire", "removedebuff")])
        self.assertEqual((unconfirmed["landed_hits"], unconfirmed["status_stack_lower_bound"],
                          unconfirmed["terminal_stack_count"], unconfirmed["evidence"]),
                         (6, 5, None, "landed_damage_reconstruction"))

    def test_known_carrier_other_actor_and_instance_do_not_add_packet_credit(self):
        events = [event(0, "Wildfire", targetInstance=2)]
        events += [dict(x, targetInstance=2) for x in packet_hits(5)]
        events += [event(6, "Blazing Shot", "damage", target=20, targetInstance=2, packetID=6, amount=100),
                   event(6, "Blazing Shot", "damage", targetInstance=1, packetID=7, amount=100),
                   event(6, "Blazing Shot", "damage", source=2, targetInstance=2, packetID=8, amount=100),
                   event(10, "Wildfire", "damage", targetInstance=2, amount=999)]
        result = score(events)
        self.assertEqual(result["landed_hits"], 5)
        self.assertEqual((result["hits"], result["outcome"], result["evidence"]),
                         (5, "partial", "landed_damage_reconstruction"))


if __name__ == "__main__":
    unittest.main()
