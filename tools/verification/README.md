# Release verification: stage 1 (single repository)
This CI-only slice preserves the numeric-tag release process and existing plugin package names. A tag still builds with that exact version. It now runs the **same full offline gate** as ordinary CI against the newly built DLL, verifies every ZIP member against the tested file snapshot, stages the exact verified package, writes a manifest and rechecks its SHA/source/receipt immediately before publication. There is no rebuild or repackage after validation. This is not cross-repository promotion of an earlier tag-independent artifact; pair release is a later stage.

## Run the cheap checks
From repository root (PowerShell 7):
    ./tools/verification/Test-ReleaseEvidence.ps1
    ./tools/verification/Test-ReleaseEntrypoint.ps1 -Plugin RSR

The second script runs real gate/promotion scripts in a unique temporary synthetic git checkout, substituting only fake CLI commands and files. It deliberately demonstrates missing/failed test, wrong model source, changed DLL, stale output or mismatched package rejection. It never invokes GitHub, builds a plugin or publishes anything. The numeric tag guard is locally simulated. Temporary files are isolated; no local game config touched.

## Full native release gate (Windows CI / game-closed local only)
Exact SDK 10.0.404 is selected by tracked global.json (known installed and available from Microsoft metadata). Restore the plugin with --locked-mode, restore/build GameData as existing workflow. GameData has no tracked lock file; its existing restore remains unlocked. Download Dalamud archive once, verify integrity via optional DALAMUD_ARCHIVE_SHA256 repository variable (set to an independently verified vendor/archive hash, not invented); if absent, manifest explicitly says recorded, not pinned. Do not call floating latest immutable. Then build Release and run:
    ./tools/verification/Invoke-RotationReleaseChecks.ps1 -DalamudArchive <same archive used to prepare SDK> -EvidenceDirectory <new empty output directory>

Mandatory inventory is 27 current non-replay test folders + 11 explicit checks: scorer, replay-tool tests, FightSim compile, Wildfire receipt, Bard Apex, DoT targeting, target prefix, public historical, synthetic DMU, VPR compile/replay. Add/remove a suite only by updating the mandatory inventory and independent smoke fixture, reviewing the new gate coverage. Missing suite/report or a failed exit prevents a validated manifest. Source (actual checkout commit/tree, not PR display head), exact SDK, tracked lock files, downloaded archive provenance, built file SHA, suite logs, model runner/report hashes and package SHA are recorded. Models are labeled offline; no assertion of native gameplay or full actual-data coverage. Private replay settings/logs remain a separate local gate.

Publish only uses staged latest.zip and release-manifest.json after read-only publication guard verifies current numeric tag/source/profile, exact tested DLL and all members, gate receipt/log hashes and ZIP SHA. CI stores the evidence directory including logs. This prevents accidental build/publish byte drift, not cryptographic signing against a malicious CI actor. Future stage: versioned immutable Dalamud+shared RSR/BMR pair artifact attestation, actual-data and private evidence, loaded-runtime identity. On branch conflicts/new tests, rebase onto approved verified upstream head and rerun smoke/full native gate; never loosen fixture inventory merely to turn green.

### Named Ranged selection source receipt

The independent `Ranged-selection-source-receipt` gate verifies all 268 tracked BRD/MCH selector case receipts, 52 method fingerprints, nine actual consumed source/fixture digests, the exact summary, and 12 negative mutations of the result in memory. Its JSON output is itself retained and hashed by the existing release evidence mechanism. The original `RangedActionSelectionCheck` gate remains required; a zero exit alone is insufficient. This checks source-linked modeled selection, not native execution.
### Machinist diagnostics are not selector operations

Two independently named gates, `Mch-diagnostic-purity` and `Mch-diagnostic-source-receipt`, require the actual linked MCH selector/UI/logger tests and all 15 exact case receipts plus five embedded source file SHA256s. The verifier compares them against the checkout and rejects nine in-memory negative mutations (red/skip/missing/duplicate case, missing/duplicate summary, mismatched/missing/duplicate source). The JSON receipt includes the exact runner DLL/log digest and source commit/tree; it is included in the enclosing release evidence. The game and native action boundary is modeled, not live.
