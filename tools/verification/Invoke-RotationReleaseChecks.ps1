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
  'ActionExecutionTimingCheck','BlmGcdAbilityBoundaryCheck','BLMSyncPlusPolicyCheck','BRDPlanFailureCheck','BmrPlanOccurrenceObservationCheck','BmrTimelineObservationCheck','CandidatePurityCheck',
  'CommandHandlerCheck','ConfigIpcThreadCheck','CountdownEndCheck','DelayedFreeTargetCheck','FinalKillCheck',
  'MCHPlanFallbackCheck','MCHSyncPlusPolicyCheck','MCHSyncPolicyCheck',
  'MchWildfireCausalBoundaryCheck','NativeBoundaryCheck','NoCastingStatusWindowCheck',
  'OwnedCommandQueueCheck','PartyBuffListCheck','PhysicalShadowObservationCheck','PlannedMchUtilityWeaveCheck',
  'RangedActionSelectionCheck','RotationConfigLifecycleCheck','SAMActionSelectionCheck',
  'SAMCycleCheck','SAMSyncPlusPolicyCheck','StatusEffectObservationCheck','SyncTrackingCheck',
  'TargetingDecisionCheck','VPRActionSelectionCheck','VPRSyncPlusPolicyCheck','WeaveBudgetCheck'
)
$extra=@('python-mch-score','python-replay-gate','FightSim-compile','Blm-gcd-ability-policy','Wildfire-receipts','Mch-rate-applicability','Mch-queen-target','Mch-heldout-evidence','Mch-post83-heldout-evidence','Mch-diagnostic-purity','Mch-diagnostic-source-receipt','Bard-Apex','Bard-optional-jaws-payload','Ranged-selection-source-receipt','Dot-targeting','Observed-target-prefix','Observed-world-prefix','Historical-replay','Synthetic-DMU','VPR-replay-compile','VPR-causal-prefix','VPR-chain-outcomes','VPR-chain-mutations','VPR-policy-replay')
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
    $null=New-Item -ItemType File -Path $log
    & $Program @Arguments 2>&1 | Tee-Object -FilePath $log
    $code=$LASTEXITCODE
    $results.Add([ordered]@{name=$Name;exitCode=$code;log=(Get-ReleaseFileRecord $log)})
    if ($code -ne 0) { throw "Gate failed: $Name (exit $code)" }
}

# Exact source-linked specimen: no abbreviated, duplicate, altered or failed case is admissible.
function Assert-BardOptionalJawsPayloadTranscript {
    param([string]$Log)
    $expected=@(
        'PASS fixture admits native-modeled transformed Blast before deadline'
        'PASS finite last-chance Blast outranks optional early jaws: expected BlastArrowPvE, got BlastArrowPvE'
        'PASS one selected modeled GCD spends Blast before it expires rather than dropping entitlement'
        'PASS long Blast entitlement preserves optional burst snapshot: expected IronJawsPvE, got IronJawsPvE'
        'PASS no Blast entitlement preserves optional burst snapshot: expected IronJawsPvE, got IronJawsPvE'
        'PASS disabled Blast preserves optional burst snapshot: expected IronJawsPvE, got IronJawsPvE'
        'PASS synced level without Blast preserves optional burst snapshot: expected IronJawsPvE, got IronJawsPvE'
        'PASS genuinely due ordinary jaws remains prior even if Blast short: expected IronJawsPvE, got IronJawsPvE'
        'PASS no-burst ordinary Blast remains: expected BlastArrowPvE, got BlastArrowPvE'
        'PASS imminent downtime skips optional snapshot, keeps existing Blast: expected BlastArrowPvE, got BlastArrowPvE'
        'PASS AoE last-chance Blast outranks optional early jaws: expected BlastArrowPvE, got BlastArrowPvE'
        'PASS AoE distant Blast preserves optional snapshot: expected IronJawsPvE, got IronJawsPvE'
        'PASS existing early Hawk spend remains prior rather than altering other payload policies: expected RefulgentArrowPvE, got RefulgentArrowPvE'
        'PASS currently untargetable actor cannot admit Blast: expected None, got None'
        'PASS entitlement exactly one normal GCD does not gain last-chance privilege: expected IronJawsPvE, got IronJawsPvE'
        'PASS insufficient modeled current application lead preserves optional snapshot: expected IronJawsPvE, got IronJawsPvE'
        'PASS unknown actor lifetime cannot enlarge last-chance exception: expected IronJawsPvE, got IronJawsPvE'
        'PASS short target lifetime keeps ordinary existing Blast, no optional snapshot: expected BlastArrowPvE, got BlastArrowPvE'
        'PASS Blast resolved to another actor does not enlarge exception: expected IronJawsPvE, got IronJawsPvE'
        'PASS unknown timer sentinel does not gain last-chance privilege: expected IronJawsPvE, got IronJawsPvE'
        'PASS competing Barrage expiring preserves existing optional branch: expected IronJawsPvE, got IronJawsPvE'
        'PASS competing Barrage unknown preserves existing optional branch: expected IronJawsPvE, got IronJawsPvE'
        'PASS competing Barrage distant preserves existing optional branch: expected IronJawsPvE, got IronJawsPvE'
        'PASS competing ResonantArrowReady expiring preserves existing optional branch: expected IronJawsPvE, got IronJawsPvE'
        'PASS competing ResonantArrowReady unknown preserves existing optional branch: expected IronJawsPvE, got IronJawsPvE'
        'PASS competing ResonantArrowReady distant preserves existing optional branch: expected IronJawsPvE, got IronJawsPvE'
        'PASS competing RadiantEncoreReady expiring preserves existing optional branch: expected IronJawsPvE, got IronJawsPvE'
        'PASS competing RadiantEncoreReady unknown preserves existing optional branch: expected IronJawsPvE, got IronJawsPvE'
        'PASS competing RadiantEncoreReady distant preserves existing optional branch: expected IronJawsPvE, got IronJawsPvE'
        'PASS ordinary Barrage remains before Blast outside optional branch: expected RefulgentArrowPvE, got RefulgentArrowPvE'
        'PASS manual AutoBurst off with live buffs preserves optional snapshot: expected IronJawsPvE, got IronJawsPvE'
        'PASS pending observation preserves prior finite timer rather than using current buff as confirmed snapshot'
        'PASS later finite jump stores observation-time estimate after buff faded, not an application-receipt multiplier'
        'PASS timer jump alone samples current buff even with no modeled native action request or effect'
        'BRD optional Jaws/Blast boundary: 34 passed, 0 failed; actual selector with modeled status/native action boundary.'
    )
    $actual=@(Get-Content -LiteralPath $Log)
    if($actual.Count -ne 35){throw 'Bard-optional-jaws-payload invalid exact 34-case transcript'}
    for($i=0;$i -lt $expected.Count;$i++){
        if($actual[$i] -cne $expected[$i]){throw 'Bard-optional-jaws-payload invalid exact 34-case transcript'}
    }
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
    foreach($check in $testSuites){
        # The BLM boundary harness extracts exact source; other suites receive the built artifact.
        $checkInput=if($check -in 'BlmGcdAbilityBoundaryCheck','CandidatePurityCheck'){$root}else{$dll}
        Invoke-Gate $check dotnet @('run','--project',"tests/$check",'-c','Release','--',$checkInput)
        if($check -eq 'CandidatePurityCheck'){
            $lines=@(Get-Content -LiteralPath (Join-Path $evidence 'CandidatePurityCheck.log'))
            $pass=@($lines | Where-Object {$_ -clike 'PASS *'})
            $expected=@(
                foreach($job in 'SAM','VPR'){
                    foreach($mode in 'control','same','reject','throw','observed-boss','not-auto'){"PASS $job dungeon $mode"}
                    foreach($mode in 'accepted-boss','nested-boss-trash','initial-actual-boss','long-actual-trash','actual-boss-complete','nonauto-default','prepull-default'){"PASS $job scoped dungeon $mode"}
                }
            )
            if($pass.Count -ne 26 -or @($lines | Where-Object {$_ -match '^(FAIL|INVALID|SKIP)(\s|$)'}).Count -ne 0 -or
                @($lines | Where-Object {$_ -ceq 'Scoped dungeon observation: 26/26 passed'}).Count -ne 1){
                throw 'CandidatePurityCheck missing exact 26-case transcript'
            }
            foreach($label in $expected){
                if(@($pass | Where-Object {$_ -ceq $label}).Count -ne 1){throw 'CandidatePurityCheck missing exact 26-case transcript'}
            }
        }
    }
    # Independently verify every reviewed selector case and actual consumed source receipt.
    # A zero exit from the source harness alone is not proof that all required cases ran.
    Invoke-Gate 'Ranged-selection-source-receipt' python @(
        'tools/verification/Check-RangedSelectionReceipt.py',
        '--log',(Join-Path $evidence 'RangedActionSelectionCheck.log'),
        '--manifest','tests/RangedActionSelectionCheck/required-receipts.json',
        '--source-root',$root,'--source-commit',$snapshot.source.commit,'--source-tree',$snapshot.source.tree)
    Invoke-Gate 'python-mch-score' python @('-m','unittest','discover','-s','tools/mch_score','-p','test_*.py','-v')
    $gate='tests/FightSim/replay_gate'
    Invoke-Gate 'python-replay-gate' python @('-m','unittest','discover','-s',$gate,'-p','test_*.py','-v')
    Invoke-Gate 'FightSim-compile' dotnet @('build','tests/FightSim/FightSim.csproj','-c','Release')
    $sim='tests/FightSim/bin/Release/net10.0/FightSim.dll'
    $timeline='tests/FightSim/timelines/fru-mch-AWXjPmH98Vqhzya4-7.json'
    Invoke-Gate 'Blm-gcd-ability-policy' dotnet @($sim,'tests/FightSim/timelines/fru-blm-BbK-1.json','--check-blm-gcd-ability')
    Invoke-Gate 'Wildfire-receipts' dotnet @($sim,'--check-mch-wildfire-receipt')
    Invoke-Gate 'Mch-rate-applicability' dotnet @($sim,'--check-mch-rate-applicability')
    Invoke-Gate 'Mch-queen-target' dotnet @($sim,'--check-mch-queen')
    if(@(Get-Content -LiteralPath (Join-Path $evidence 'Mch-queen-target.log') | Where-Object {$_ -ceq 'MCH Queen/P5 decisions: 265 assertions passed; 0 failed.'}).Count -ne 1){throw 'Mch-queen-target missing full 265-assertion transcript'}
    # This gate preserves an observed timing counterexample, never claims six live credits.
    Invoke-Gate 'Mch-heldout-evidence' dotnet @($sim,'--check-mch-held-out-wildfire')
    if(@(Get-Content -LiteralPath (Join-Path $evidence 'Mch-heldout-evidence.log') | Where-Object {$_ -ceq 'Held-out observation: model 5/6, earlier-effect control 6/6, observed maximum status 5/6; 5 controls passed.'}).Count -ne 1){throw 'Mch-heldout-evidence missing exact observation transcript'}
    # Preserve both later observed credit-loss cases as a separate diagnostic,
    # not as a timing-policy success. Fail closed on any missing/duplicate/red receipt.
    Invoke-Gate 'Mch-post83-heldout-evidence' dotnet @($sim,'--check-mch-post83-held-out-wildfire')
    $post83Expected=@(
        'PASS A fixed effect simulator credits six but observed terminal stack is 5 of six actual landed effects'
        'PASS B fixed effect simulator credits five, six actual landed effects, observed terminal stack five'
        'PASS five observed stack updates follow five respective landed effects; no sixth update inferred'
        'PASS A/B final effect to observed removal margins .805s/.089s; not server deadlines'
        'PASS receipt continuation has expired before both final effect observations'
        'PASS A FMF request alone neither confirms action nor opens GCD receipt boundary'
        'PASS A observed FMF latency .542s and only one confirmed FMF receipt'
        'PASS A matched Hypercharge receipt follows confirmed FMF sequence'
        'PASS A WF-to-FMF request cadence falls within successful range; observed FMF response latency above comparator range'
        'PASS B two observed FMF requests .984s apart; neither request alone is an effect or fresh GCD'
        'PASS B one matched FMF effect confirms retry sequence only; earlier unmatched request remains unresolved'
        'PASS B matched Hypercharge receipt does not resolve earlier unmatched FMF'
    )
    $post83Log=@(Get-Content -LiteralPath (Join-Path $evidence 'Mch-post83-heldout-evidence.log'))
    $post83Passed=@($post83Log | Where-Object {$_ -clike 'PASS *'})
    if($post83Passed.Count -ne 12 -or @($post83Log | Where-Object {$_ -match '^(FAIL|INVALID|SKIP)(\s|$)'}).Count -ne 0){
        throw 'Mch-post83-heldout-evidence missing exact named control inventory'
    }
    foreach($label in $post83Expected){
        if(@($post83Passed | Where-Object {$_ -ceq $label}).Count -ne 1){
            throw 'Mch-post83-heldout-evidence missing exact named control inventory'
        }
    }
    if(@($post83Log | Where-Object {$_ -clike 'Post-#83 held-out observation:*'}).Count -ne 1 -or
        @($post83Log | Where-Object {$_ -ceq 'Post-#83 held-out observation: A model 6/6, B model 5/6; both observed terminal 5/6; 12 controls passed.'}).Count -ne 1 -or
        @($post83Log | Where-Object {$_ -clike 'DIAGNOSTIC HOLD:*'}).Count -ne 1 -or
        @($post83Log | Where-Object {$_ -ceq 'DIAGNOSTIC HOLD: A normal request spacing with delayed FMF observation and B unmatched FMF request/retry are distinct evidence classes. No server-rejection, legal late-weave slack, or clipping inference.'}).Count -ne 1){
        throw 'Mch-post83-heldout-evidence missing exact observation summary or HOLD'
    }
    Invoke-Gate 'Mch-diagnostic-purity' dotnet @($sim,'--check-mch-diagnostic-purity')
    Invoke-Gate 'Mch-diagnostic-source-receipt' python @(
        'tools/verification/Check-MchDiagnosticReceipt.py','--log',(Join-Path $evidence 'Mch-diagnostic-purity.log'),
        '--dll',$sim,'--source-root',$root,'--source-commit',$snapshot.source.commit,'--source-tree',$snapshot.source.tree)

    Invoke-Gate 'Bard-Apex' dotnet @($sim,$timeline,'--check-brd-apex-policy')
    Invoke-Gate 'Bard-optional-jaws-payload' dotnet @($sim,$timeline,'--check-brd-optional-jaws-payload')
    Assert-BardOptionalJawsPayloadTranscript (Join-Path $evidence 'Bard-optional-jaws-payload.log')
    Invoke-Gate 'Dot-targeting' dotnet @($sim,$timeline,'--check-dot-targeting')
    Invoke-Gate 'Observed-target-prefix' dotnet @($sim,$timeline,'--check-target-prefix')
    # Positive observed-world gate. Legacy world-oracle counterexample remains an opt-in red.
    Invoke-Gate 'Observed-world-prefix' dotnet @($sim,$timeline,'--check-observed-world-prefix','--observed-world-only')
    Invoke-Gate 'Historical-replay' python @("$gate/replay_gate.py",'--dll',$sim,'--source-commit',$snapshot.source.commit,'--report',(Join-Path $evidence 'replay-regression-report.json'))
    Invoke-Gate 'Synthetic-DMU' python @("$gate/dmu_gate.py",'--dll',$sim,'--source-commit',$snapshot.source.commit,'--report',(Join-Path $evidence 'dmu-regression-report.json'))
    Invoke-Gate 'VPR-replay-compile' dotnet @('build','tests/VPRLogReplay/VPRLogReplay.csproj','-c','Release')
    $vpr='tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll'
    Invoke-Gate 'VPR-causal-prefix' dotnet @($vpr,'--fixtures',"$gate/vpr-fixtures",'--output',(Join-Path $evidence 'vpr-causal-prefix'),'--check-causal-prefix')
    Invoke-Gate 'VPR-chain-outcomes' dotnet @($vpr,'--fixtures',"$gate/vpr-fixtures",'--output',(Join-Path $evidence 'vpr-chain-outcomes'),'--check-chain-outcomes')
    Invoke-Gate 'VPR-chain-mutations' python @('tests/VPRLogReplay/check_chain_mutations.py','--dll',$vpr,'--fixtures',"$gate/vpr-fixtures")
    # Full causal stress remains intentionally nonzero for unfinished/expired/interrupted evidence.
    Invoke-Gate 'VPR-policy-replay' python @("$gate/vpr_gate.py",'--dll',$vpr,'--source-commit',$snapshot.source.commit,'--report',(Join-Path $evidence 'vpr-regression-report.json'))
    foreach($report in 'replay-regression-report.json','dmu-regression-report.json','vpr-regression-report.json'){
        $model=Get-Content -LiteralPath (Join-Path $evidence $report) -Raw|ConvertFrom-Json
        if($model.sourceCommit -cne $snapshot.source.commit -or @($model.differences).Count -ne 0){
            throw "Model report missing or not a green exact-source result: $report"
        }
    }
    $gateResult=New-ReleaseGateResult $snapshot $required $results.ToArray()
    Write-ReleaseJson $gateReceipt $gateResult
    if ((Get-ReleaseFileRecord $package).sha256 -cne $initialZip.sha256) {
        throw 'The built ZIP changed while running tests'
    }
    $manifest=Complete-ReleaseEvidence $root $dir $package $snapshot $gateResult $required $gateReceipt
    $manifest['modelEvidence']=@(
        foreach($model in @($sim,$vpr)){Get-ReleaseFileRecord $model}
        foreach($report in 'replay-regression-report.json','dmu-regression-report.json','vpr-regression-report.json'){
            Get-ReleaseFileRecord (Join-Path $evidence $report)
        }
    )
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
