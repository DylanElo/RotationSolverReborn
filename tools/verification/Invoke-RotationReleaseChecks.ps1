[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$DalamudArchive,
    [Parameter(Mandatory)][string]$EvidenceDirectory
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseEvidence.ps1"
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$dir=Join-Path $root 'bin/Release'
$dll=Join-Path $dir 'RotationSolver.dll'
$package=Join-Path $dir 'RotationSolver/latest.zip'
$names=@('ECommons.dll','RebornMaterial.dll','RotationSolver.deps.json','RotationSolver.dll','RotationSolver.json')
$testSuites=@(
  'ActionExecutionTimingCheck','BLMSyncPlusPolicyCheck','BmrPlanOccurrenceObservationCheck','BmrTimelineObservationCheck','CandidatePurityCheck',
  'CommandHandlerCheck','ConfigIpcThreadCheck','CountdownEndCheck','FinalKillCheck',
  'MCHPlanFallbackCheck','MCHSyncPlusPolicyCheck','MCHSyncPolicyCheck',
  'MchWildfireCausalBoundaryCheck','NativeBoundaryCheck','NoCastingStatusWindowCheck',
  'OwnedCommandQueueCheck','PartyBuffListCheck','PhysicalShadowObservationCheck','PlannedMchUtilityWeaveCheck',
  'RangedActionSelectionCheck','RotationConfigLifecycleCheck','SAMActionSelectionCheck',
  'SAMCycleCheck','SAMSyncPlusPolicyCheck','StatusEffectObservationCheck','SyncTrackingCheck',
  'TargetingDecisionCheck','VPRActionSelectionCheck','VPRSyncPlusPolicyCheck','WeaveBudgetCheck'
)
$extra=@('SyncTrackingCheck-compile','python-mch-score','python-replay-gate','FightSim-compile','Wildfire-receipts','Bard-Apex','Dot-targeting','Observed-target-prefix','Historical-replay','Synthetic-DMU','VPR-replay-compile','VPR-policy-replay')
$required=@($testSuites+$extra)
if ((Test-Path -LiteralPath $EvidenceDirectory) -and @(Get-ChildItem -LiteralPath $EvidenceDirectory -Force).Count) {
    throw 'Evidence directory must be empty'
}
$evidence=(New-Item -ItemType Directory -Force -Path $EvidenceDirectory).FullName
$gateReceipt=Join-Path $evidence 'gate-receipt.json'
$results=[System.Collections.Generic.List[object]]::new()

function Invoke-Gate {
    param([string]$Name,[string]$Program,[string[]]$Arguments)
    Write-Host "== $Name"
    $log=Join-Path $evidence "$Name.log"
    & $Program @Arguments 2>&1 | Tee-Object -FilePath $log
    $code=$LASTEXITCODE
    $results.Add([ordered]@{name=$Name;exitCode=$code;log=(Get-ReleaseFileRecord $log)})
    if ($code -ne 0) { throw "Gate failed: $Name (exit $code)" }
}

Push-Location $root
try{
    # Check inventory deliberately; adding/removing a suite requires explicit gate review.
    $discovered=@(Get-ChildItem -LiteralPath tests -Directory |
        Where-Object Name -notin 'FightSim','VPRLogReplay' |
        Select-Object -ExpandProperty Name)
    if (Compare-Object ($discovered | Sort-Object) ($testSuites | Sort-Object)){
        throw "Rotation check inventory changed; review testSuites"
    }
    $snapshot=New-ReleaseSnapshot $root $dir $names 'RotationSolver.dll' $DalamudArchive 'offline-native-policy-and-replay-model'
    Write-ReleaseJson (Join-Path $evidence 'build-snapshot.json') $snapshot
    $initialZip=Assert-ReleaseZip $package @($snapshot.files)
    $tracking='tests/SyncTrackingCheck/bin/Release/net10.0/SyncTrackingCheck.dll'
    $observationReport=Join-Path $evidence 'observation-contract-report.json'
    foreach($check in $testSuites){
        if($check -ceq 'SyncTrackingCheck'){
            # Old combined golden is still an intentional diagnostic; the mandatory
            # runner verifies its exact C0 hashes plus all current scoped coverage.
            Invoke-Gate 'SyncTrackingCheck-compile' dotnet @('build','tests/SyncTrackingCheck/SyncTrackingCheck.csproj','-c','Release')
            Invoke-Gate $check python @('tests/SyncTrackingCheck/verify_observation_contract.py','--dll',$tracking,'--source-commit',$snapshot.source.commit,'--report',$observationReport)
        }else{
            Invoke-Gate $check dotnet @('run','--project',"tests/$check",'-c','Release','--',$dll)
        }
    }
    Invoke-Gate 'python-mch-score' python @('-m','unittest','discover','-s','tools/mch_score','-p','test_*.py','-v')
    $gate='tests/FightSim/replay_gate'
    Invoke-Gate 'python-replay-gate' python @('-m','unittest','discover','-s',$gate,'-p','test_*.py','-v')
    Invoke-Gate 'FightSim-compile' dotnet @('build','tests/FightSim/FightSim.csproj','-c','Release')
    $sim='tests/FightSim/bin/Release/net10.0/FightSim.dll'
    $timeline='tests/FightSim/timelines/fru-mch-AWXjPmH98Vqhzya4-7.json'
    Invoke-Gate 'Wildfire-receipts' dotnet @($sim,'--check-mch-wildfire-receipt')
    Invoke-Gate 'Bard-Apex' dotnet @($sim,$timeline,'--check-brd-apex-policy')
    Invoke-Gate 'Dot-targeting' dotnet @($sim,$timeline,'--check-dot-targeting')
    Invoke-Gate 'Observed-target-prefix' dotnet @($sim,$timeline,'--check-target-prefix')
    Invoke-Gate 'Historical-replay' python @("$gate/replay_gate.py",'--dll',$sim,'--source-commit',$snapshot.source.commit,'--report',(Join-Path $evidence 'replay-regression-report.json'))
    Invoke-Gate 'Synthetic-DMU' python @("$gate/dmu_gate.py",'--dll',$sim,'--source-commit',$snapshot.source.commit,'--report',(Join-Path $evidence 'dmu-regression-report.json'))
    Invoke-Gate 'VPR-replay-compile' dotnet @('build','tests/VPRLogReplay/VPRLogReplay.csproj','-c','Release')
    $vpr='tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll'
    Invoke-Gate 'VPR-policy-replay' python @("$gate/vpr_gate.py",'--dll',$vpr,'--source-commit',$snapshot.source.commit,'--report',(Join-Path $evidence 'vpr-regression-report.json'))
    foreach($report in 'replay-regression-report.json','dmu-regression-report.json','vpr-regression-report.json','observation-contract-report.json'){
        $model=Get-Content -LiteralPath (Join-Path $evidence $report) -Raw|ConvertFrom-Json
        if($model.sourceCommit -cne $snapshot.source.commit -or @($model.differences).Count -ne 0){
            throw "Model report missing or not a green exact-source result: $report"
        }
    }
    # The mandatory contract report must attest the exact runtime and all
    # required job/mode groups; an empty generic success report is not accepted.
    $obs=Get-Content -LiteralPath $observationReport -Raw|ConvertFrom-Json -AsHashtable
    $trackerFile=Get-ReleaseFileRecord $tracking
    if($obs.schema -ne 1 -or $obs.pinnedCommit -cne 'a7918b8a5d9bc2e04e7bbee3b721648ade198df0' -or
        $obs.dllSha256 -cne $trackerFile.sha256 -or $obs.generatorSha256 -cnotmatch '^[0-9A-F]{64}$' -or
        $obs.runnerSha256 -cnotmatch '^[0-9A-F]{64}$'){
        throw 'Observation contract report identity mismatch'
    }
    $trackedSourcePaths=@(
      'RotationSolver/RebornRotations/Magical/BLM_SyncPlus.cs',
      'RotationSolver/RebornRotations/Melee/SAM_SyncPlus.cs',
      'RotationSolver/RebornRotations/Melee/VPR_SyncPlus.cs',
      'RotationSolver/RebornRotations/Ranged/MCH_SyncPlus.cs',
      'RotationSolver/RebornRotations/Shared/SyncTracking.cs')
    $harnessPaths=@(
      'tests/SyncTrackingCheck/Program.cs','tests/SyncTrackingCheck/Boundary.cs.txt',
      'tests/SyncTrackingCheck/SyncTrackingCheck.csproj','tests/SyncTrackingCheck/verify_observation_contract.py',
      'tests/SyncTrackingCheck/make_observation_oracle.py',
      'tests/SyncTrackingCheck/observation-oracle/canonical-source-sha256.json',
      'tests/SyncTrackingCheck/expected.txt','tests/SyncTrackingCheck/expected-historical-only.txt')
    if(Compare-Object @($obs.sourceHashes.Keys|Sort-Object) @('C0','C3','candidate','harness'|Sort-Object)){
        throw 'Observation contract report source inventory mismatch'
    }
    foreach($sourceSet in 'C0','C3','candidate','harness'){
        $expectedPaths=if($sourceSet -ceq 'harness'){$harnessPaths}else{$trackedSourcePaths}
        if(Compare-Object @($obs.sourceHashes[$sourceSet].Keys|Sort-Object) @($expectedPaths|Sort-Object)){
            throw "Observation contract report source inventory mismatch: $sourceSet"
        }
        foreach($path in $expectedPaths){
            if($obs.sourceHashes[$sourceSet][$path] -notmatch '^[0-9A-Fa-f]{64}$'){throw "Observation contract report source hash malformed: $path"}
        }
    }
    if($obs.sourceHashes.harness['tests/SyncTrackingCheck/make_observation_oracle.py'] -cne $obs.generatorSha256 -or
       $obs.sourceHashes.harness['tests/SyncTrackingCheck/verify_observation_contract.py'] -cne $obs.runnerSha256){
        throw 'Observation contract report source identity mismatch'
    }
    $allJobs=@('MCH','VPR','SAM','BLM')
    $changed=@('VPR','SAM')
    $unchanged=@('MCH','BLM')
    $groupSpec=[ordered]@{
        'pinned-C0-full'=@{jobs=$allJobs;r=600000;h=174496}
        'pinned-C0-historical'=@{jobs=$allJobs;r=0;h=174496}
        'current-unchanged-full'=@{jobs=$unchanged;r=600000;h=174496}
        'current-all-historical'=@{jobs=$allJobs;r=0;h=174496}
        'current-original-full-diagnostic'=@{jobs=$changed;r=600000;h=174496}
        'C0-changed-random'=@{jobs=$changed;r=600000;h=0}
        'C3-random'=@{jobs=$changed;r=600000;h=0}
        'current-changed-random'=@{jobs=$changed;r=600000;h=0}
    }
    if(Compare-Object @($obs.groups.Keys|Sort-Object) @($groupSpec.Keys|Sort-Object)){
        throw 'Observation contract report group inventory mismatch'
    }
    foreach($group in $groupSpec.Keys){
        $spec=$groupSpec[$group];$actual=$obs.groups[$group]
        if(Compare-Object @($actual.Keys|Sort-Object) @($spec.jobs|Sort-Object)){
            throw "Observation contract report job inventory mismatch: $group"
        }
        foreach($job in $spec.jobs){
            $row=$actual[$job]
            if($row.random -ne $spec.r -or $row.historical -ne $spec.h -or $row.sha256 -cnotmatch '^[0-9A-F]{64}$'){
                throw "Observation contract report row/hash mismatch: $group/$job"
            }
        }
    }
    foreach($job in $unchanged){
        if($obs.groups['pinned-C0-full'][$job].sha256 -cne $obs.groups['current-unchanged-full'][$job].sha256){
            throw "Observation contract report unaffected full trace mismatch: $job"
        }
    }
    foreach($job in $allJobs){
        if($obs.groups['pinned-C0-historical'][$job].sha256 -cne $obs.groups['current-all-historical'][$job].sha256){
            throw "Observation contract report historical trace mismatch: $job"
        }
    }
    if((Compare-Object @($obs.rowComparisons.Keys|Sort-Object) @($changed|Sort-Object)) -or
       (Compare-Object @($obs.intentionalOldDivergence.Keys|Sort-Object) @($changed|Sort-Object))){
        throw 'Observation contract report comparison inventory mismatch'
    }
    $expectedOld=@{VPR=302717;SAM=140233}
    $expectedFull=@{
        VPR='663EA6736467F8072B28B0AC53124F34EBA81551B3EFDF7441D9F2DDA63D61B8'
        SAM='64E1EC89B16E926A1E19DA0F478E668677E0A01A80F86BEFC059657F43539C2C'
    }
    foreach($job in $changed){
        $row=$obs.rowComparisons[$job];$old=$obs.intentionalOldDivergence[$job]
        $currentSha=$obs.groups['current-changed-random'][$job].sha256
        if($row.rows -ne 600000 -or $row.differences -ne 0 -or
            $row.c3Sha256 -cne $obs.groups['C3-random'][$job].sha256 -or
            $row.candidateSha256 -cne $currentSha -or $row.c3Sha256 -cne $currentSha -or
            $old.rows -ne 600000 -or $old.differences -ne $expectedOld[$job] -or
            $old.oldSha256 -cne $obs.groups['C0-changed-random'][$job].sha256 -or
            $old.candidateSha256 -cne $currentSha -or
            $obs.groups['current-original-full-diagnostic'][$job].sha256 -cne $expectedFull[$job] -or
            $obs.groups['pinned-C0-full'][$job].sha256 -ceq $expectedFull[$job]){
            throw "Observation contract report exact comparison mismatch: $job"
        }
    }
    $gateResult=New-ReleaseGateResult $snapshot $required $results.ToArray()
    Write-ReleaseJson $gateReceipt $gateResult
    if ((Get-ReleaseFileRecord $package).sha256 -cne $initialZip.sha256) {
        throw 'The built ZIP changed while running tests'
    }
    $manifest=Complete-ReleaseEvidence $root $dir $package $snapshot $gateResult $required $gateReceipt
    $manifest['modelEvidence']=@(
        foreach($model in @($sim,$vpr,$tracking)){Get-ReleaseFileRecord $model}
        foreach($report in 'replay-regression-report.json','dmu-regression-report.json','vpr-regression-report.json','observation-contract-report.json'){
            Get-ReleaseFileRecord (Join-Path $evidence $report)
        }
    )
    $manifest['observationContractReport']=Get-ReleaseFileRecord $observationReport
    Write-ReleaseJson (Join-Path $evidence 'release-manifest.json') $manifest
    # Promote the validated ZIP bytes, never rebuild under the publication step.
    $releaseZip=Join-Path $evidence 'latest.zip'
    Copy-Item -LiteralPath $package -Destination $releaseZip
    if((Get-ReleaseFileRecord $releaseZip).sha256 -cne $manifest.package.sha256){throw 'Staged package SHA mismatch'}
    Write-Host "Validated build/package SHA256 $($manifest.package.sha256)"
} catch {
    # Preserve any available gate logs on failure, with no misleading success receipt.
    Write-ReleaseJson (Join-Path $evidence 'failure.json') ([ordered]@{error=$_.Exception.Message;gates=$results.ToArray()})
    throw
} finally {Pop-Location}
