# Synthetic DMU Machinist replay gate

This adds a five-phase continuous FightSim gate to the **separate synthetic** corpus. It does not change the 17-case historical FFLogs baseline, the five VPR policy fixtures, or installed software.

## Provenance

- Source fixture for nominal phase windows: checked-in `tests/FightSim/dmu-mch-plan.json` at RSR `a89766f38dcd411042e33963c095caa52eeba9c6`, itself derived from BMR state tree `252a1d92f20648e77fc1622161bd13cbdbef276d`. The nominal 1120s fixture is **not** a recorded clear. The synthetic model uses real encounter OIDs and hitbox radii from BMR `DMUEnums.cs`, and territory 1363 from RSR.
- Early-bound scenario's rounded P1 187s and first P2 hit 198s are based on seven recorded P2 visits' MCH action-effect timing envelopes. They do **not** establish exact boss targetability. No raw logs, actor IDs, account IDs, exact dates/times, saved live settings, character names, or private configuration are committed.
- All P2 completion and P3–P5 timings are synthetic; actor HP curves, positions, party buffs, plan windows and asymmetric target-loss cases are controlled inputs, not observed facts. Other scenario variants change timing deliberately for regression exposure. They are not predictions of the user's party or evidence that a real pull could clear.
- Uses the normal FightSim Driver with compiled MCH_Plan/MCH_SyncPlus production rotation sources, offline action execution and game boundary fakes. Actual OID/territory activates the DMU branch of the fake FinalKillIn. The separately compiled production-source FinalKillCheck also covers every intermediate DMU boss and final P5. No forecast is inferred from later actual outcomes: the unknown downtime forecast follows the existing non-FRU model, and actor lifespans remain scenario ground truth.
- The idealized continuous 120s plan-window scheduler is fixed at construction and omits any actual party-specific plan. "no-plan" means empty modeled plan windows, not a network/native IPC outage. No native movement, mitigation timing, target range, actual packet delivery, synced-level or live plugin certification. The old `--check-dmu-mch-sim` remains separate.

## What fails

Missing or duplicate scenario/seed, skipped phase, targeted action or applied damage against an inactive actor, Wildfire recast <120 seconds (20ms step tolerance), missing detonation or fewer than six same-target modeled weaponskill applications, P4 Barrel token carrying across >30s exit gap, no target switch after first P3 actor ends, inappropriate intermediate FinalKillIn, and meaningful changes to frozen modeled casts/applications, per-phase potency or transition resource snapshots.

The same-target weaponskill application count is not the server-recorded Wildfire stack count; the damage model and casts are not calibrated against a complete live DMU clear. Each scenario is one continuous reset with two deterministic seeds. Stored snapshot values are rounded to four decimals as in the historical gate; event order is preserved. A passing snapshot is an equality check and guardrail, not proof the modeled reference is optimal.

## Run

```powershell
dotnet build tests/FightSim/FightSim.csproj -c Release
python tests/FightSim/replay_gate/dmu_gate.py --dll tests/FightSim/bin/Release/net10.0/FightSim.dll --source-commit (git rev-parse HEAD) --report "$env:TEMP/dmu-regression-report.json"
dotnet run --project tests/FinalKillCheck -c Release
```

The committed baseline is the output of the new harness against the unchanged RSR production sources at `a89766f3`. To review an intentional change, use `--record` with an alternative candidate report path; the runner will refuse to write the committed baseline. Inspect behavior before approving changes. Do not automatically rebaseline.
