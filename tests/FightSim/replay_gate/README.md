# Historical replay regression gate

The existing unit/selector checks remain first-class: they test specific safety and behavior rules. This gate adds **before/after historical outcomes** so changing a decision cannot pass merely because an assertion is too narrow. It is offline, not a game client or native action-manager test.

## Corpus and baseline

- `cases.json`: 17 already-tracked FFLogs-derived timelines (15 FRU and 2 M11S), MCH Plan (9), BRD Plan (5), BLM SyncPlus (3), seeds 0 and 1. No new FFLogs requests or original logs. Existing timeline filenames remain unchanged. The committed `config.json` is deliberately an explicit empty/default profile, not Dylan's private configuration.
- `vpr-fixtures`: five reduced historical VPR policy replay inputs (light, cruiser, heavy, DMU, FRU), extracted from the existing local log-derived study. Actor ID replaced with a constant; target IDs mapped to sequential fixture-local integers; target names replaced; only fields read by the policy harness retained. No source report codes, character names, account IDs, combatant IDs, raw log lines, or original private configuration. Relative event times, game action names, target base IDs, and job/buff metadata remain. All five original and sanitized model summaries and full traces matched after the target remap. This is a modeled policy replay, not a damage simulator.
- `baseline.json` and `vpr-baseline.json` are pinned to the exact pre-gate main commit `286b239dbfde2d01ed76b16b7fc580f2708a1c20`, after PRs #26-28. This is the accepted offline reference, **not** a claim of live perfection.

For FightSim, the comparator uses per-seed action sequences and damage application hashes (including event order, targets, timing, damage and application), per-action and phase output, total potency/s, original input digest and HP threshold verdicts. Numeric values are rounded to four decimals to avoid meaningless tiny arithmetic changes. Diagnostic NOTE text is not behavioral. VPR compares action trace and resource/sequence counts with the harness's own illegal/stall/sequence checks. No potency comparison for VPR. Missing/duplicated cases, malformed replay, missing seeds/reference, input/config drift, nonzero subprocess exit and changed modeled outputs fail the gate.

## Local check (PowerShell from repo root)

```powershell
$sha = git rev-parse HEAD
$gate = 'tests/FightSim/replay_gate'
python -m unittest discover -s $gate -p 'test_*.py' -v
dotnet build tests/FightSim/FightSim.csproj -c Release
python "$gate/replay_gate.py" --dll tests/FightSim/bin/Release/net10.0/FightSim.dll --source-commit $sha --report "$env:TEMP/fightsim-regression.json"
dotnet build tests/VPRLogReplay/VPRLogReplay.csproj -c Release
python "$gate/vpr_gate.py" --dll tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll --source-commit $sha --report "$env:TEMP/vpr-regression.json"
```

`Build` CI runs the same gates for main pushes and PRs, uploading the compact result reports. `--source-commit` identifies the clean checkout used to build the DLL; do not reuse a stale binary. For an additional private settings comparison, supply `--config <private-file>` on both record and compare, keep reports and that alternative baseline local, and never commit the file. The default CI profile is independent of local XIVLauncher settings.

## Intentional changes, not silent re-baselining

Do not overwrite the committed baseline just to get a green check. Inspect the candidate report and actual before/after changes; verify targeted unit tests, then get maintainer approval of the behavior change. Only explicitly approved expected changes may be promoted to a versioned baseline. `--record --report <new-path>` writes a candidate (never the committed baseline directly), from an explicitly built and identified checkout; compare and review before replacing the checked-in snapshot. Baseline and fixture changes must be separately visible in review. A behavior change is a review signal, not automatically a bug; equality also cannot prove the old baseline was correct.

## Negative controls and coverage limits

- Comparator unit tests: missing seeds/fights/reference, changed action at equal damage, damage application changes, resource changes, and benign diagnostics.
- Real simulator control: 2.40s vs the original MCH GCD changes actual trace/application hashes and fails the comparison. No production setting was changed.
- The simulator compiles real rotation/selection code against an offline modeled boundary; network effects, action manager/native IPC, movement, current patch/live strategies, synced-level charge behavior and future job/fight coverage still require separate validation. SAM has focused regression checks but no whole-fight replay here. DMU MCH has a separate synthetic full-fight gate ([DMU.md](DMU.md)), not a historical full-fight MCH fixture. Synced-level charges and failure/recovery boundaries are checked separately in NativeBoundaryCheck. Do not interpret an equal replay as a live performance certification.
