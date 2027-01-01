# Pending SAM phase-horizon contract (2027-01-02)

**This is a test and design proposal only. No production rotation changes.** The
current consumer cannot prove a future actor-specific targetability window. Do
not set `Ending=true`, dump all Kenki, or promote a GCD from a global ETA
merely to make these cases green.

## Reproduction

Run the existing source-extraction harness in its proposed-contract mode:

```powershell
dotnet run --project tests/SAMActionSelectionCheck -c Release -- --phase-horizon-contract
```

The expected current outcome is **red** for the two positive cases, which
call the actual source of `SAM_SyncPlus.GeneralGCD`, `CycleState`,
`CanUseReadyAction`, and `SAMSyncCycle.Select` (not a rewritten approximation).
The existing harness supplies external actor and `CanUse` inputs. Its
`CycleCombo` stub returns no action; a result reported as "combo fallback"
means the extracted selector deferred the echo to the normal combo branch.
Other tests in the normal suite are unchanged and still exercise that
fallback separately.

The synthetic evidence record, `PhaseHorizonSample` in `Boundary.cs.txt`, is
**not** an implemented IPC method or observed encounter replay. It names
the inputs that a future producer would need to supply. A positive sample
has 2 Sen, a 2.15s GCD, a legally executable Kaeshi with 15s left, no live
buff or terminal target, a queued GCD, a confirmed closing event,
a safe immediate impact, and no legal further impact before 21s.
The exact existing selector falls through to combo. The paired case targets
a different actor than the hard-selected one. In contrast, deliberately
identical global forecast floats are supplied in the negative cases. They
must not cause a blanket spend.

These exploratory cases are separate from the required current CI mode
until their missing producer and consumer are implemented together.
They do not weaken existing assertions or bless the current positive-case
failure. Passing the negative cases with the old code does **not** prove
it validates the proposed record: it never reads it in the first place.
Do not merge or claim phase support on the strength of these tests.

## The missing production fact

`RotationSolver/Engine/State/DataCenter.BMR.cs` exposes
`BMRNextDowntimeIn` and `BMRNextDowntimeEndIn` as independent floats.
`BossModUpdater.cs` obtains them separately through BMR IPC, normalizes
unknowns and can hold a due start. These are useful estimates, but there
is no coupled actor identity, encounter epoch, receipt time, validity
interval, targetability observation, guaranteed bounds, or complete
alternate-actor coverage. A due zero or a positive-only end timer is
especially not proof of the next targetable opportunity.

`SAMSyncPlusScheduler.Evaluate` can return Hold/Dump for the global timer
while `SAMCycleState.Ending` only describes target dying or short TTK.
A Kaeshi can be discarded at a real phase boundary if neither concept
captures that boundary. Conversely, global raid downtime estimates can
refer to a boss that is not the action's target. The current behavior is
under-informed, not a reason to use a stronger guess. ACT after the fact can
establish a real absence, but reading a replay's later targetable event
before its arrival is oracle leakage.

### Required contract and strict proof

Use a versioned, immutable target-availability observation, captured in the
same decision snapshot. Bind it to the actor (including spawn identity or
generation) that the *native current action candidate* actually resolves.
Include encounter generation, a monotonic receipt timestamp, an expiry
timestamp, and the producer's confirmed event or authored hard-bound
provenance. Validate all of it before consuming bounds; a forecast-only,
stale, unknown, contradictory, or unrelated observation supplies no authority.

Only consider a window-specific echo promotion if:

1. The echo's existing native requirements pass, including the actual
   adjusted action and target, own proc duration through execution, and
   the user's movement/utility/safety constraints. Targetability is observed
   now; a forecast never makes an unavailable actor available.
2. A current impact is guaranteed safe by the earliest loss bound. The
   latest possible current impact includes queue, cast, and observed
   application delay with a documented conservative margin. Do not
   substitute a fixed 2s for these quantities.
3. The latest guaranteed end of the current opportunity precedes the
   earliest impact possible if the player spends this GCD elsewhere.
4. All other eligible legal targets are covered by the evidence. The
   earliest possible next eligible impact must be after the latest plausible
   expiry of the echo. This covers long absence whilst refusing short,
   unknown, branch-dependent, or alternate-target windows.
5. Mandatory utility still has priority and native validation remains at
   the final command boundary. A rejected action is not a spent proc.
   Re-resolve the candidate or verify the selected target identity again;
   if it differs from the one supplying the horizon, recompute or fall back.

If any condition is unknown, preserve ordinary selection. Expired or
infinite sentinel values are unknown, not evidence of an infinite absence.
Strict comparisons should conservatively handle equality and packet
uncertainty. A proof of a safe hit is about application, not the button
press or a cast start.

The proposed narrow change is to feed an independently proven
`MustConsumeThisKaeshiNow` fact into the actual cycle selector after
resolving this echo (and meeting the existing status guard). This affects
only the decision to retain that specific ready echo for normal combo
filler. Do not globally set Ending or replace the cycle policy. Keep the
original behavior if the echo is unavailable or a more urgent ready payload
is present; if both windows are closing, derive an explicit loss comparison
from legal action order, not an arbitrary priority. This draft's positive
cases intentionally have one ready echo competing with ordinary filler.
Include competing Ogi/Tendo, mandatory Feint/defensive/utility ownership,
death/revival, and a late candidate replacement in a later full command
boundary test. They are not modeled by this GCD-only harness.

## Independent Senei/Guren economy

The current helper (`SAM_SyncPlus.cs:968-971` in the audit pin) really
does couple Senei/Guren release to Ikishoten being on cooldown. At 90
Kenki with ready Ikishoten legitimately held for buffs, a native Senei
candidate can be rejected whilst the cheap Shinten/Kyuten spender is
authorized by the existing cap protection. The diagnostic at the bottom
of the contract prints the exact source policy pair. The terminal target
does release Senei, and a ready Zanshin still retains its 50 Kenki.

At level 100 [the official job guide](https://na.finalfantasyxiv.com/jobguide/samurai/)
gives both Senei and Shinten a 25-Kenki cost, with 800 and 250 potency
respectively; Senei/Guren share their own recast group, whose 60s recast
is trait-gated at 94. This establishes the independent cooldown and
opportunity cost, not that using Senei immediately always wins. A
later partial or full-party overlap can justify saving it. The native
cost/recast/availability is authoritative, especially when synced.

To choose a different policy, first add sequence-level SAM replay that
measures independent uses and realized buffed hits. Compare both ready,
Iki held for 0/5/20/30s, buff absent, charge cap, one vs multiple legal
weaves, terminal target, short/long absence, no Zanshin vs 50/75 Kenki
with a ready Zanshin, and native low-level cost/recast. Track current and
next use before the final observed target opportunity. The 3087 existing
cycle checks validate useful cadence/proc invariants but do not simulate
that full oGCD economy. Until those checks show a strict benefit and no
lost expected use or resource regression, **do not** remove the coupling
or overwrite the saved Trust-party preference on suspicion alone.

## Release gate

1. A versioned, actor-scoped native or encounter event producer is
   implemented and checked independently. No guessed phase ETA is
   promoted to "confirmed." Include rejection of stale/future samples,
   replacement actors, resets, uncertain branches, and alternatives.
2. Connect producer to candidate selection and then make this strict
   contract green; add race tests through actual final command arbitration.
3. Preserve the existing 24 action-selection checks and 3087
   cycle/scenario and compiled-policy checks. Verify synced-level and AoE
   behavior, which partly delegates to the inherited SAM implementation.
4. Check private ACT/native decision receipts with matching build and config.
   A synthetic positive only proves the pure contract; it does not certify
   that the producer can supply such a bound live. No live test or change
   is part of this proposal.

### Current verification status

Foundation `b028090c3594a617ad6b95ff4fa1738f049f88b7`, production source unchanged.
Proposed contract: 18/20; only the two positive cases fail, as intended.
Normal action-selection checks: 24/24. Existing compiled-policy/cycle/scenario
checks: 3087/3087 against the foundation plugin DLL. Existing SAM SyncPlus
policy suite: all passed. No new production binary is required for this
test-only proposal. These are separate gates, not a combined "pass."
