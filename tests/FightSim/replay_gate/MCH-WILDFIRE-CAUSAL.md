# Wildfire causal fixtures (v1)

**Frozen observational evidence, no new rotation policy.** The fixture preserves 30 real Wildfire observations from three earlier raid sessions, with actor identities replaced by case-local "victim"/"other"/"self_or_party", timestamps converted to integer offsets relative to Wildfire's logged action effect, and original log/report identifiers and records excluded. One case has both native sequence/selection observations and ACT effect/target-side status observations; the other 29 have effect and status observations only. No post-deployment native observations are represented.

## What the failures show

| Family | Five-credit cases | Current change's coverage |
|---|---:|---|
| FMF already consumed, optional Reassemble selected after WF and before HC | 4 | Receipt continuation changes this specific choice when the native effect, victim, Heat, slot and legality checks agree. Native evidence for the original bad choice is preserved on m9s-01; three older cases show the same effect order, not proven same internal flag. |
| Required external Tactician used before HC | 1 | Not solved by suppressing optional Reassemble. Retain mitigation and inspect whether a different legal weave can cover the actual damage window. |
| Paid HC already running when WF joins, FMF later | 1 | Not a request-to-status gap. Existing narrowly scoped P4 preparation guard addresses its described condition; do not infer the new receipt bridge fixes the running-HC path. |
| Ordinary WF→FMF→HC, marginal final weapon-skill credit | 3 | Still a timing/credit deadline problem even with intended action ordering. |
| Six-credit controls | 21 | Retain all successful sequences when reviewing a candidate. |

In six of nine failures, six weapon-skill effects on the victim occur before the logged status removal, yet only five target-side stack credits are observed. Counting effects or button presses is not a credit oracle.

The 21 successful controls supply 104 Blazing Shot effect→observed credit intervals of 842–851ms, 20 FMF intervals of 1021–1029ms, and only one Drill interval (1162ms). The fastest observed Blazing interval would still place the three nominal-order failures 37, 81 and 81ms after the observed status removal. These intervals combine observations and are **not known native server deadlines**. The sensitivity test must not be used as evidence of an exact latency threshold or of a promised extra sixth stack.

## Tests

From repo root:

    python -m unittest discover -s tests/FightSim/replay_gate -p "test_mch_wildfire_causal_cases.py" -v
    dotnet run --project tests/MchWildfireCausalBoundaryCheck -c Release

The Python tests validate all 30 case-local records, genuine matched-victim credit count, naive-effect-count counterexamples, observed deadline sensitivities, the one actual two-slot request prefix and failure-family distinctions. The linked C# test exercises real production WeaveBudget and MchWildfireContinuation against the exact relative sequence observed in m9s-01: external Tactician and RSR Barrel use the previous two slots; only FMF's effect opens the next epoch; accepted WF and confirmed effect precede visible status; the candidate HC replaces the observed second optional Reassemble only if native utility has not reserved that slot. It cannot take a third weave or double-submit HC inside the receipt observation gap. That one bounded counterfactual is not an actual subsequent fight or guarantee of server credit.

## Separate plan admission boundary

This fixture set is not authorization for extra off-window Barrel/WF pairs. The plan's recovery lease prototype still requires native dispatch ownership and actual plan occurrence/revision and legal second-action evidence before enabling optional paired entry. Keep recovered late-window semantics and FRU-specific prep separately identifiable; a previous-window grace timer or hidden-window compatibility value alone is not evidence that another complete pair is recoverable.

A later implementation should be tested against this fixture set, retain the genuine mitigation windows, distinguish actual server credit from damage/action effect and compare any intentional whole-fight replay differences without overwriting the frozen observations.
