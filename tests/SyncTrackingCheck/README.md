# Sync tracker regression check

Run `dotnet run --project tests/SyncTrackingCheck -c Release` from the repository root. CI runs it with the other checks.

It compiles the raid buff scan and dungeon boss tracker of `MCH_SyncPlus`, `VPR_SyncPlus`, `SAM_SyncPlus` and `BLM_SyncPlus`, with `RebornRotations/Shared`, against a fake game. Each job runs 4000 seeded random state sequences and the raid buff windows of the listed FightSim logs at 10 Hz. After every step it records buff counts, expected buff names, observed buffs, learned buff windows (VPR), anchor worthiness, dungeon state and log lines. `expected.txt` holds one SHA256 per job, first taken from the code before the trackers were shared.

It does not cover burst decisions, the scan cache against a real clock, or the native game.

## When it fails

Write the full traces for the old and the new code, then compare them to find the first differing step (`r<seed>.<step>` or `<fight> <seconds>`):

```powershell
git worktree add ..\tracker-base origin/main
dotnet run --project tests/SyncTrackingCheck -c Release -- --repo ..\tracker-base --dump ..\trace-before
dotnet run --project tests/SyncTrackingCheck -c Release -- --dump ..\trace-after
```

The old `--update` path is intentionally disabled in this candidate; it must not rewrite the original diagnostic baseline.

## Candidate purity architecture experiment (SAM/VPR only; not a replacement baseline)

The frozen full default gate remains deliberately red for SAM and VPR until this
intentional policy change is reviewed. MCH/BLM remain byte-identical; no hash
was replaced in `expected.txt`. **Do not run `--update` merely to pass CI.**
The old random test directly called observation methods while injecting a
hypothetical target, mutated status state repeatedly at the same clock, and
sometimes began/ended combat or changed mode in arbitrary order. These are
excellent adversarial inputs, but not evidence of 140k/302k live misdecisions.

Separate historical-only gate, frozen from the exact a7918b8 baseline raw
traces (17 existing FightSim logged-buff timelines, 174,496 samples per job):

```powershell
dotnet run --project tests/SyncTrackingCheck -c Release -- --historical-only
```

All four jobs must pass this subset. It checks tracker observations, not
native dispatch, actual combat decisions, movement, DPS, or a live replay.

For a causal comparison use the pinned original worktree:
`a7918b8a5d9bc2e04e7bbee3b721648ade198df0` (or a descendant whose
RotationSolver/RebornRotations files are unchanged; generator verifies them).
From the **candidate** checkout, save the full original/candidate trace for
comparison and run three old-source ablations. Use unique scratch directories.
Raw outputs are several GB; do not commit them.

```powershell
$base = (Resolve-Path ..\tracker-base).Path
dotnet run --project tests/SyncTrackingCheck -c Release -- --repo $base --dump tracker-baseline
dotnet run --project tests/SyncTrackingCheck -c Release -- --dump tracker-candidate
dotnet run --project tests/SyncTrackingCheck -c Release -- --repo $base --jobs SAM,VPR --random-only --annotated --dump oracle-C0
1..3 | ForEach-Object {
  python tests/SyncTrackingCheck/make_observation_oracle.py $base "oracle-C$_-sources" $_
  dotnet run --project tests/SyncTrackingCheck -c Release -- --repo "oracle-C$_-sources" --jobs SAM,VPR --random-only --dump "oracle-C$_"
}
dotnet run --project tests/SyncTrackingCheck -c Release -- --jobs SAM,VPR --random-only --dump oracle-Candidate
python tests/SyncTrackingCheck/compare_observation_oracle.py . --verify
```

The comparison uses the old production Scan and VPR learning callback, not the
new projection algorithm:
- C0 original (with separate diagnostic annotations; stripping those must
  exactly reproduce the original trace).
- C1 replace the two observation methods' hypothetical scheduler target with
  the actual actor preference for each job.
- C2 on top of C1, remove the old clock/roster/target cache for explicit
  observations. A repeated clock value is not an invocation/frame identity.
- C3 on top of C2, accept boss evidence only for the actual targetable,
  engaged enemy boss while player is in combat. Preserve the 90s legacy
  fallback and the rest of the tracker.
- Candidate must match all 600k random trace rows per job to C3, independently
  of differences with the old golden. `--verify` also checks the annotated
  baseline and candidate raw traces match their full-dump random prefixes.

Observed results are in observation-oracle/annotated-partitions.json. Counts
between adjacent stages overlap/cancel; do not add them mechanically.
The C3→candidate difference is exactly zero for both jobs. The per-stage
metadata describes the current row, not the historical source of a persistent
learned-window or tracker-state difference.

A separate source-linked property suite belongs in CandidatePurityCheck:
fixed sampled worlds comparing pure Project with legacy Scan, plus a twin
control with/without nested rejected probes comparing actual decisions and
history. Those tests complement, not replace, the tracker comparison.

## Mandatory observation-contract runner (candidate release gate, pending integration review)

```powershell
dotnet build tests/SyncTrackingCheck/SyncTrackingCheck.csproj -c Release
python tests/SyncTrackingCheck/verify_observation_contract.py --dll tests/SyncTrackingCheck/bin/Release/net10.0/SyncTrackingCheck.dll --source-commit (git rev-parse HEAD) --report observation-contract-report.json
```

The input commit must match HEAD and the exact current compared production files.
The pinned immutable a7918b8 Git object must be present (shallow checkout is not enough).
No job selection or update argument is exposed by the mandatory runner.
It verifies the old frozen expected.txt against the original Git blob, checks
the historical-only hash file against its independently captured constants,
verifies canonical old C0 source and its independently transformed C3 source
against pinned file/inventory and generator hashes, runs all four original
full C0 hashes, all four current and pinned historical hashes, the two unchanged
current full hashes, requires the two original full diagnostics to fail in exactly
the reviewed way, and compares each of 600,000 ordered random C3/candidate
rows for VPR and SAM. A separate raw C0/current comparison requires the exact
intentional old divergence counts (VPR 302,717, SAM 140,233) and reviewed hashes. Missing or extra jobs, counts, rows, source files, or hash
digests fail. Trace files are temporary, removed after comparison; report
records the exact source commit, generator, compiled tracker DLL, per-group
hashes/counts and row comparisons. Python -O cannot disable these checks.
This is a source-linked tracker gate, not a native plugin or live claim.
The 48 focused candidate property checks, action selection checks and original
VPRLogReplay golden remain separately required.
