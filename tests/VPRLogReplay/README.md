# VPR log-backed whole-fight policy replay

This harness compiles actual VPR Sync selection/scheduler methods from the requested source snapshot. It advances its own resource/combo/cooldown state throughout all five complete FFLogs fights. The modeled native boundary is deliberately separate from source selection; this is not an in-game action engine or damage simulator.

No new packages: Roslyn comes from the .NET SDK. Requires .NET 10 and Python 3.

```powershell
$study = 'C:\Users\dylan\.codex\visualizations\2026\10\18\01a14df8-f0f4-79e1-9282-279fa2013767\vpr-top-study'
python tests/VPRLogReplay/prepare.py $study "$study\replay\fixtures"
dotnet run --project tests/VPRLogReplay -- --fixtures "$study\replay\fixtures" --source-directory "$study\replay\before-source" --output "$study\replay\before"
dotnet run --project tests/VPRLogReplay -- --fixtures "$study\replay\fixtures" --output "$study\replay\current"
python tests/VPRLogReplay/compare.py "$study\replay" .
```

The preserved pre-change VPR source lives in the study's `replay/before-source` folder; `--source-directory` is mandatory for a historical comparison. Omitting it always uses current source. A snapshot taken after the shared tracker was added also needs `RebornRotations/Shared/SyncTracking.cs` in that folder. The fixture directory and output directory are mandatory arguments.

`REPORT.md` in the output's parent records modeled assumptions and limitations, per-fight before/current/reference counts and source hashes. Each run emits summaries and full modeled action timelines. Checks reject illegal casts/resource ranges, incomplete or overlapping Reawaken sequences, and unexplained active-target stalls above two seconds. They do not assert matching top-player action counts or claim rDPS improvement.

External observed Medicated windows are replayed with auto-potion disabled. Exact log-derived targetability/target lifetime approximations and favorable melee/facing are environmental calibration, not evidence that current live predictors or arbitrary movement are modeled. Reference casts never update the simulated gauge/cooldowns or choose its actions. See `REPORT.md` for the remaining assumptions and visible regression tradeoffs.

The timing iteration additionally snapshots `ViperRotation.cs` and `CustomRotation_OtherInfo.cs` beside both VPR files. The harness extracts the actual Vice/Ire readiness expressions and shared FinalKill helper from that same snapshot. It polls production selection each 20ms frame, passes the actual predicted GCD (or a neutral placeholder when none exists) into ability selection, and advances resources only on execution. Coil follow-ups use the 30s venom lifetime; Fury follow-ups use their 60s Poised lifetime. Native adjusted recasts use the same observed per-action median calibration as execution. Dying follows the verified saved/default thresholds: TTK <= 10 seconds or last observed raw target HP below 2%; those HP transitions are external log conditions, not calculated damage from the model. FRU and DMU final-kill classification uses the actual helper's BaseId guards (Pandora and the last Kefka); other phases are not automatically final kills.

```powershell
dotnet run --project tests/VPRLogReplay -c Release -- --fixtures "$study\replay\fixtures" --source-directory "$study\replay\baseline-95EEF" --output "$study\replay\timing-context-before"
dotnet run --project tests/VPRLogReplay -c Release -- --fixtures "$study\replay\fixtures" --source-directory "$study\replay\timing-final-40AB-source" --output "$study\replay\timing-final-40AB-after"
python tests/VPRLogReplay/score.py "$study\replay\fixtures" "$study\replay\timing-context-before" "$study\replay\timing-final-40AB-after" "$study\replay\timing-final-40AB-coverage"
```

Each run records all four source hashes. `score.py` emits per-hit/per-source potency coverage and a clearly hypothetical multiplier sensitivity grid; critical/direct-hit chance buffs stay separate from ordinary damage buffs. No player stats or actual potion benefit are inferred from absent gear metadata. See the generated `COVERAGE.md` and `coverage.json` for assumptions and adverse as well as favorable changes.

The final timing snapshot's Sync SHA256 is `40AB09E5873DCB3F92E61B983C592102712241B2A7EC055727DDDB3ECECB7CA6`, compared with the immediately preceding deployed-policy source `95EEF8B426CC42D423F6EC8E78E743E343CA41B47583E3BF898D97DB7F6F36FE`. All five full fights pass the same resource, sequence-completion and stall checks. Completed Reawaken sequences remain 97; DMU retains one token expiry, and Heavy gains one Fury with gauge loss falling from 60 to 50. Other fights retain their complete action outcomes. The source-separated report retains lower Heavy Brotherhood coverage. These are modeled policy results; no deployment or live-game verification is performed by this harness.

Native territory IDs are fixture context verified from encounter territory data. Actor BaseIds remain raw FFLogs enemy metadata. The final classifier requires the actual territory/actor pair; unknown contexts preserve resources. Timeline diagnostics distinguish shared FinalKillIn from the VPR candidateFinalKillIn certificate. Earlier DMU phase 2 therefore has no final-kill certificate, even though the unchanged shared helper returns an actor-lifetime value.

## Native weave boundary correction (DMU follow-up)

Earlier timing reports are preserved as historical model outputs. The current engine retries an empty ability selection every 20ms and enforces the production shared limit of two confirmed oGCD effects per executed GCD. Queue admission follows the verified native formula: remaining shared GCD time must exceed both 0.5 seconds and the saved VPR Action6Head (0.25) times the current shared GCD recast total. The current executed action duration represents that shared recast total. The 0.65-second modeled effect lock and 0.72-second effect spacing remain calibration assumptions; they are not native constants. Cross-phase BMR downtime-end knowledge is unknown, represented as float.MaxValue, rather than inferred from a future log return.

The corrected installed-policy baseline is `replay/timing-dmu-token-sharedqueue2-before` using the immutable `timing-final-40AB-source`. All five fights pass resource, completed-sequence and stall checks. An independent full-timeline scan in `execution-checks.json` confirms at most two oGCDs per GCD for every fight. Reawaken counts are cruiser20, DMU25, FRU22, heavy12 and light17; token expiries are zero except DMU2. Thus earlier DMU expiry counts and cadence diagnoses are superseded. No new production fix or damage improvement follows from correcting the harness.

## Final DMU token timing comparison

Final Sync source `ECA5D54602B45B754A638F055DE5A1A5427CD9A6683DFDBF232B4B13A71521AA` is captured with the other three source files in `replay/timing-dmu-token-final-source`. Against installed-policy 40AB under the same corrected native queue/two-weave boundary, DMU token expiries fall from two to zero and completed Reawakens increase from 25 to 26. Fury changes 38 to 37, Ire 10 to 9, and Vice remains 28. Every action total and source-coverage result for the other four fights remains unchanged. All five timelines pass illegal-resource, complete-Reawaken and stall checks; independent timeline scans confirm at most two confirmed weaves per GCD.

The full-action normalized potency sensitivity changes by +1581.695 to +2072.507 in DMU across 7,776 hypothetical scenarios; exact burst-family coverage changes by +4992.477 to +5586.179 across 1,944 scenarios. Other fights are neutral. These are bounded model indicators, not actual DPS/rDPS. Raw human-count differences, ideal melee/facing, historical calibration, perfect external boss boundaries, representative normal combos, and modeled animation spacing remain limitations. Cross-phase downtime-return knowledge is not supplied to production selection.

```powershell
dotnet run --project tests/VPRLogReplay -c Release -- --fixtures "$study\replay\fixtures" --source-directory "$study\replay\timing-dmu-token-final-source" --output "$study\replay\timing-dmu-token-final-after"
python tests/VPRLogReplay/score.py "$study\replay\fixtures" "$study\replay\timing-dmu-token-sharedqueue2-before" "$study\replay\timing-dmu-token-final-after" "$study\replay\timing-dmu-token-final-coverage"
```

### Opt-in observed-world diagnostic (C13)

Run `--fixtures tests/FightSim/replay_gate/vpr-fixtures --output <new-directory> --observed-world-only` with VPRLogReplay to expose interruptions without the target lifetime and future downtime oracle. Reached target loss remains the historical log proxy, while future TTK is unknown, forecast flags are unknown and buff names are learned from reached intervals. Per-case output retains expiry events and measured modeled targetable/unavailable time within the resource window. A window can have targetable time and still not have a legal enough GCD/weave opportunity; observed elapsed targetable seconds alone do not establish avoidability. Future log duration, fixed action timings, actual buff end, ideal melee range/facing, and simplified receipts remain model assumptions. The diagnostic collects all fixtures before returning nonzero if any sequence is interrupted, unfinished, illegal, or stalls. This is a stress test, not a revised golden baseline or a recommendation for live rotation changes.

Use `--check-causal-prefix` with the same fixtures and separate output directory to verify a matching action/decision prefix, oracle negative control, and reached loss control. The historical VPR baseline remains untouched.

### Reawaken observation horizon and release acceptance

The opt-in causal stress emits `<case>-chain-outcomes.json`: reached modeled Reawaken start, generation, completion and expiry events; exclusive observation horizon; last processed frame; terminal kind (`fixture-end` or `prefix-limit`); and explicit completed, expired, restarted, right-censored or invalid chain classification. It uses the actual modeled deadline, never the unavailable future target lifetime. A terminal chain with remaining generations and no observed expiry is **right-censored**, not complete and not a demonstrated avoidable loss. An observation frame exactly at the modeled deadline cannot establish the strictly-later expiry; observations continuing beyond the deadline without an event are invalid. A restart or invalid sequence cannot be hidden as right-censored. Actor changes during a player-resource chain do not invalidate a valid sequence. These are modeled action/effect events, not native request/action-effect receipts; fixture-end is not independently verified kill.

The full causal diagnostic intentionally remains nonzero on incomplete chains (including observation-censored chains). Resource-expiry and overcap evidence also remains visible in its original separate output. Do not promote this evidence into the frozen oracle baseline.

Required release checks are now the opt-in positive FightSim world prefix, VPR causal prefix, chain-outcome controls and source mutation controls, in addition to the previous historical regressions. The legacy FightSim world-oracle diagnostic and full VPR causal stress are known-red opt-in diagnostics, not silently waived or included in the passing historical gate.

```sh
dotnet tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll --fixtures tests/FightSim/replay_gate/vpr-fixtures --output /tmp/vpr-chain --check-chain-outcomes
python tests/VPRLogReplay/check_chain_mutations.py --dll tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll --fixtures tests/FightSim/replay_gate/vpr-fixtures
```
The mutation gate uses copied runner bytes, exact production source copies and a modified scorer template in temporary directories. Four independent mutants must trigger their exact named behavioral assertion; a crash or compiler failure alone does not count.

### Additional opt-in receipt-limited and observed-HP diagnostics (draft #33/#38 successor)

The current observed-world diagnostic deliberately retains retrospectively recorded external buff end times. The older #33 experiment instead provided a one-poll duration placeholder for an active status (or no remaining duration once its removal is reached) and withheld timeline availability. These are separate model assumptions; replacing the existing diagnostic would change the evidence. The following optional test-only mode retains its stricter proxy **in addition** to the frozen oracle and existing observed-world tests:

```sh
dotnet tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll --fixtures tests/FightSim/replay_gate/vpr-fixtures --output /tmp/vpr-receipt-prefix --check-receipt-prefix
dotnet tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll --fixtures tests/FightSim/replay_gate/vpr-fixtures --output /tmp/vpr-receipt --receipt-limited-only
dotnet tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll --fixtures tests/FightSim/replay_gate/vpr-fixtures --output /tmp/vpr-receipt-hp --receipt-limited-only --hp-samples /local/actor-hp-samples
```

The first command compares actual source-linked policy-facing observation and action prefixes at two representative cutoffs per fixture, with oracle negative controls, and separately checks active-status duration leakage in the existing model and synthetic actor-specific HP action/input prefixes. The synthetic HP controls use fabricated values, not private logs. The second and third are stress experiments, which can return nonzero; never re-record the golden baseline, mark existing causal red as passing, or equate model counterexamples to native failure.

External HP files (optional, local only) must be named `<fixture label>.json` and contain `{"label":"<fixture label>","samples":[{"t":0,"target":1,"ratio":0.95},...]}`. Times must be monotonic receipt/observation times; target IDs must match the anonymized fixture identities. They are not arbitrary future forecasts or inferred from reference casts. The adapter requires three distinct fresh samples within a 30s window spanning at least 1s, resets after HP recovery and never shares data across actors. It returns an explicit nullable HP-to-zero proxy and quality, not a confidence guarantee. A healthy target can become unavailable long before theoretical HP reaches zero. Action-time HP evidence is emitted separately, and the causal chain and expiry evidence remains intact. No native gameplay, DPS, or fix certification. The old #33/#38 DMU counterexamples remain historical findings from their exact older models; do not claim that updated policy still reproduces the same occurrence without actually running it. The existing mandatory release gates and fixtures remain unchanged.
