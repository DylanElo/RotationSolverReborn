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

If the change in behaviour is intended, run with `--update` and commit the new `expected.txt`.
