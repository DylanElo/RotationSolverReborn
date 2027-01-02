# Smoke the actual release-check entry point using fake external CLI commands and synthetic files.
# This tests orchestration/fail-closed behavior, not the native DLL or game.
param([Parameter(Mandatory)][ValidateSet('RSR','BMR')][string]$Plugin)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/ReleaseEvidence.ps1"
$testRoot=[IO.Directory]::CreateTempSubdirectory('ffxiv-release-entry-').FullName
$oldGithub=$env:GITHUB_SHA; $oldPin=$env:DALAMUD_ARCHIVE_SHA256; $oldRefType=$env:GITHUB_REF_TYPE; $oldRefName=$env:GITHUB_REF_NAME
$oldAppData=$env:APPDATA
$env:GITHUB_SHA=''; $env:DALAMUD_ARCHIVE_SHA256=''; $env:GITHUB_REF_TYPE='tag'; $env:GITHUB_REF_NAME='1.2.3.4'
$env:APPDATA=(New-Item -ItemType Directory -Path (Join-Path $testRoot 'appdata')).FullName
$null=New-Item -ItemType Directory -Force -Path (Join-Path $env:APPDATA 'XIVLauncher/addon/Hooks/dev')
$repo=(New-Item -ItemType Directory -Path (Join-Path $testRoot 'repo')).FullName
$archive=Join-Path $testRoot 'fake-dalamud.zip'
[IO.File]::WriteAllText($archive,'synthetic toolchain archive')
$script:failureMode=''
$script:toolCalls=[System.Collections.Generic.List[string]]::new()
$global:__ReleaseIntegritySmoke=[pscustomobject]@{plugin=$Plugin;repo=$repo;failureMode='';toolCalls=$script:toolCalls}
$script:completed=0

function dotnet {
    # Function intentionally shadows executable in this test scope only.
    $a=@($args); $global:__ReleaseIntegritySmoke.toolCalls.Add("dotnet $($a -join ' ')")
    $global:LASTEXITCODE=0
    if($a[0] -eq '--version'){return '10.0.404'}
    if($a[0] -eq 'run' -and $global:__ReleaseIntegritySmoke.plugin -eq 'BMR'){
        $bmrArg=@($a | Where-Object {$_ -like '-p:BmrDll=*'})
        if($bmrArg.Count -ne 1){throw 'Expected concrete tested BMR DLL arg'}
        $real=($bmrArg[0] -split '=',2)[1]
        $copy=Join-Path $global:__ReleaseIntegritySmoke.repo 'tests/EncounterDecisionCheck/bin/Release/net10.0-windows10.0.26100.0/BossModReborn.dll'
        $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $copy)
        Copy-Item -LiteralPath $real -Destination $copy -Force
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'stale-copy'){[IO.File]::WriteAllText($copy,'stale copied DLL')}
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'profile-mismatch' -or !(Test-Path -LiteralPath $env:BMR_SQPACK)){Write-Output 'NOTE running without game data (synthetic profile)'}
        Write-Output "SHA256 $((Get-ReleaseFileRecord $real).sha256)"
        Write-Output 'PASS 1 assertions against production encounter code; assembly synthetic'
        Write-Output 'FAILED GROUPS 0'
        return
    }
    if($a[0] -eq 'build'){
        if($a[1] -like '*FightSim*'){$out=Join-Path $global:__ReleaseIntegritySmoke.repo 'tests/FightSim/bin/Release/net10.0/FightSim.dll'}
        else{$out=Join-Path $global:__ReleaseIntegritySmoke.repo 'tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll'}
        $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $out)
        [IO.File]::WriteAllText($out,'synthetic compiled replay runner')
    }
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'changed-dll' -and $a[0] -eq 'run'){
        [IO.File]::WriteAllText((Join-Path $global:__ReleaseIntegritySmoke.repo 'bin/Release/RotationSolver.dll'),'mutated after checks began')
    }
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'failed-test' -and $a[0] -eq 'run'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'failed-world-prefix' -and $a -contains '--check-observed-world-prefix' -and $a -contains '--observed-world-only'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'failed-vpr-prefix' -and $a -contains '--check-causal-prefix'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'failed-vpr-chain-outcomes' -and $a -contains '--check-chain-outcomes'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'delayed-target-fail' -and $a[0] -eq 'run' -and $a[2] -ceq 'tests/DelayedFreeTargetCheck'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'blm-boundary-fail' -and $a[0] -eq 'run' -and $a[2] -ceq 'tests/BlmGcdAbilityBoundaryCheck'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'blm-policy-fail' -and $a -contains '--check-blm-gcd-ability'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'target-only-authority-fail' -and $a -contains '--check-target-only-authority'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'mch-rate-fail' -and $a -contains '--check-mch-rate-applicability'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'mch-queen-fail' -and $a -contains '--check-mch-queen'){$global:LASTEXITCODE=7}
    if($a -contains '--check-mch-queen'){
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'mch-queen-short'){Write-Output 'MCH Queen/P5 decisions: 262 assertions passed; 0 failed.';return}
        Write-Output 'MCH Queen/P5 decisions: 265 assertions passed; 0 failed.';return
    }
    if($a -contains '--check-mch-held-out-wildfire'){
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'mch-heldout-fail'){$global:LASTEXITCODE=7;return}
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'mch-heldout-wrong'){Write-Output 'Held-out observation: model 6/6, earlier-effect control 6/6, observed maximum status 5/6; 5 controls passed.';return}
        Write-Output 'Held-out observation: model 5/6, earlier-effect control 6/6, observed maximum status 5/6; 5 controls passed.';return
    }
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'mch-diagnostics-fail' -and $a -contains '--check-mch-diagnostic-purity'){$global:LASTEXITCODE=7}
    Write-Output 'synthetic native CLI response'
}
function python {
    $a=@($args); $global:__ReleaseIntegritySmoke.toolCalls.Add("python $($a -join ' ')")
    $global:LASTEXITCODE=0
    $ri=[Array]::IndexOf($a,'--report');$si=[Array]::IndexOf($a,'--source-commit')
    if($ri -ge 0 -and $si -ge 0){
        $sha=$a[$si+1]
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'wrong-source'){$sha='0'*40}
        Write-ReleaseJson $a[$ri+1] ([ordered]@{sourceCommit=$sha;differences=@()})
    }
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'ranged-receipt-fail' -and $a -contains 'tools/verification/Check-RangedSelectionReceipt.py'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'mch-diagnostic-receipt-fail' -and $a -contains 'tools/verification/Check-MchDiagnosticReceipt.py'){$global:LASTEXITCODE=7}
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'failed-vpr-chain-mutations' -and $a -contains 'tests/VPRLogReplay/check_chain_mutations.py'){$global:LASTEXITCODE=7}
    Write-Output 'synthetic model CLI response'
}
function Assert-Smoke([string]$Name,[bool]$Value){
    if(!$Value){throw "FAIL $Name"}
    $script:completed++;Write-Host "PASS $Name"
}
function Run-Entrypoint {
    param([string]$Case,[bool]$ShouldPass,[string]$Profile='no-game-data',[string]$Sqpack)
    $script:failureMode=$Case;$global:__ReleaseIntegritySmoke.failureMode=$Case
    $ev=Join-Path $testRoot "evidence-$Case-$Profile"
    $script:toolCalls.Clear()
    $failed=$false;$observedError=""
    try{
        if($Plugin -eq 'RSR'){
            & "$repo/tools/verification/Invoke-RotationReleaseChecks.ps1" -DalamudArchive $archive -EvidenceDirectory $ev 6>&1 | Out-Null
        }else{
            & "$repo/tools/verification/Invoke-EncounterReleaseChecks.ps1" -BuildDirectory "$repo/BossMod/bin/Release" -DalamudArchive $archive -EvidenceDirectory $ev -DataProfile $Profile -Sqpack $Sqpack 6>&1 | Out-Null
        }
    }catch{
        $failed=$true;$observedError=$_.Exception.Message;Write-Host "Observed rejection: $observedError"
    }
    Assert-Smoke "$Plugin $Case $Profile expected success=$ShouldPass" ($failed -ne $ShouldPass)
    $expectedErrors=@{
       'wrong-source'='Model report missing or not a green exact-source result'
       'failed-test'='Gate failed: ActionExecutionTimingCheck'
       'blm-boundary-fail'='Gate failed: BlmGcdAbilityBoundaryCheck'
       'blm-policy-fail'='Gate failed: Blm-gcd-ability-policy'
       'mch-rate-fail'='Gate failed: Mch-rate-applicability'
       'mch-queen-fail'='Gate failed: Mch-queen-target'
       'mch-queen-short'='Mch-queen-target missing full 265-assertion transcript'
       'mch-heldout-fail'='Gate failed: Mch-heldout-evidence'
       'mch-heldout-wrong'='Mch-heldout-evidence missing exact observation transcript'
       'ranged-receipt-fail'='Gate failed: Ranged-selection-source-receipt'
       'mch-diagnostics-fail'='Gate failed: Mch-diagnostic-purity'
       'mch-diagnostic-receipt-fail'='Gate failed: Mch-diagnostic-source-receipt'
       'target-only-authority-fail'='Gate failed: TargetOnly-ordinary-authority'
       'missing-target-only-gate'='Incomplete test gate inventory'
       'duplicate-target-only-gate'='Duplicate test gate invocation: TargetOnly-ordinary-authority'
       'delayed-target-fail'='Gate failed: DelayedFreeTargetCheck'
       'failed-world-prefix'='Gate failed: Observed-world-prefix'
       'failed-vpr-prefix'='Gate failed: VPR-causal-prefix'
       'failed-vpr-chain-outcomes'='Gate failed: VPR-chain-outcomes'
       'failed-vpr-chain-mutations'='Gate failed: VPR-chain-mutations'
       'changed-dll'='Tested artifact changed: RotationSolver.dll'
       'missing-inventory'='Rotation check inventory changed'
       'stale-copy'='The test loaded a different DLL'
       'missing-data'='Actual game-data profile requires explicit sqpack'
       'profile-mismatch'='Encounter data profile mismatched'
    }
    if(!$ShouldPass){Assert-Smoke "$Plugin $Case exact rejection reason" ($observedError.Contains($expectedErrors[$Case]))}
    $manifest=Join-Path $ev 'release-manifest.json'
    Assert-Smoke "$Plugin $Case manifest success only" ((Test-Path -LiteralPath $manifest) -eq $ShouldPass)
    if($ShouldPass){
        $m=Get-Content -LiteralPath $manifest -Raw|ConvertFrom-Json
        Assert-Smoke "$Plugin $Case staged package matches manifest" ((Get-ReleaseFileRecord (Join-Path $ev 'latest.zip')).sha256 -ceq $m.package.sha256)
        $source=Get-ReleaseSource $repo
        Assert-Smoke "$Plugin $Case exact source identity" ($source.commit -ceq $m.source.commit -and $source.tree -ceq $m.source.tree)
        if($Profile -eq 'no-game-data'){
            $expectedProfile=if($Plugin -eq 'RSR'){'offline-native-policy-and-replay-model'}else{'no-game-data'}
            & "$repo/tools/verification/Assert-ReleasePromotion.ps1" -EvidenceDirectory $ev -ExpectedProfile $expectedProfile
            Assert-Smoke "$Plugin final local promotion check (no upload)" $true
            $zipPath=Join-Path $ev 'latest.zip'
            $saved=[IO.File]::ReadAllBytes($zipPath);[IO.File]::WriteAllText($zipPath,'tampered after passing tests')
            $rejected=$false
            try{ & "$repo/tools/verification/Assert-ReleasePromotion.ps1" -EvidenceDirectory $ev -ExpectedProfile $expectedProfile }
            catch{$rejected=$true}
            finally{[IO.File]::WriteAllBytes($zipPath,$saved)}
            Assert-Smoke "$Plugin publication rejects tampered staged ZIP" $rejected
        }
        if($Plugin -eq 'RSR'){
            Assert-Smoke 'RSR complete gate inventory' ($m.gates.Count -eq 55 -and @($m.gates|Where-Object {$_.name -ceq 'TargetOnly-ordinary-authority'}).Count -eq 1 -and @($script:toolCalls|Where-Object {$_ -like '*tests/NativeBoundaryCheck*--check-target-only-authority*--source*'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'Mch-diagnostic-purity'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'Mch-diagnostic-source-receipt'}).Count -eq 1 -and @($script:toolCalls|Where-Object {$_ -like '*Check-MchDiagnosticReceipt.py*--source-tree*'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'Ranged-selection-source-receipt'}).Count -eq 1 -and @($script:toolCalls|Where-Object {$_ -like '*Check-RangedSelectionReceipt.py*--source-tree*'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'Mch-heldout-evidence'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'Mch-queen-target'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'Mch-rate-applicability'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'BlmGcdAbilityBoundaryCheck'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'Blm-gcd-ability-policy'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'DelayedFreeTargetCheck'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'Observed-world-prefix'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'VPR-causal-prefix'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'VPR-chain-outcomes'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'VPR-chain-mutations'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'BRDPlanFailureCheck'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'BmrPlanOccurrenceObservationCheck'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'PhysicalShadowObservationCheck'}).Count -eq 1 -and @($script:toolCalls|Where-Object {$_ -like '*tests/PhysicalShadowObservationCheck*--*RotationSolver.dll*'}).Count -eq 1 -and @($script:toolCalls|Where-Object {$_ -like '*--source-commit*'}).Count -eq 5)
        }else{
            Assert-Smoke "BMR explicit $Profile and exact copy gate" ($m.profile -ceq $Profile -and $m.gates.Count -eq 3)
        }
    }
}
try{
    $tools=(New-Item -ItemType Directory -Force -Path "$repo/tools/verification").FullName
    Copy-Item -LiteralPath "$PSScriptRoot/ReleaseEvidence.ps1" -Destination $tools
    Copy-Item -LiteralPath "$PSScriptRoot/Assert-ReleasePromotion.ps1" -Destination $tools
    if($Plugin -eq 'RSR'){
        Copy-Item -LiteralPath "$PSScriptRoot/Invoke-RotationReleaseChecks.ps1" -Destination $tools
        # Independent inventory intentionally matches pending repository test folders.
        $suiteDirs=@('ActionExecutionTimingCheck','BlmGcdAbilityBoundaryCheck','BLMSyncPlusPolicyCheck','BRDPlanFailureCheck','BmrPlanOccurrenceObservationCheck','BmrTimelineObservationCheck','CommandHandlerCheck',
          'ConfigIpcThreadCheck','CountdownEndCheck','DelayedFreeTargetCheck','FinalKillCheck','MCHPlanFallbackCheck','MCHSyncPlusPolicyCheck','MCHSyncPolicyCheck',
          'MchWildfireCausalBoundaryCheck','NativeBoundaryCheck','NoCastingStatusWindowCheck','OwnedCommandQueueCheck',
          'PartyBuffListCheck','PhysicalShadowObservationCheck','PlannedMchUtilityWeaveCheck','RangedActionSelectionCheck','RotationConfigLifecycleCheck',
          'SAMActionSelectionCheck','SAMCycleCheck','SAMSyncPlusPolicyCheck','StatusEffectObservationCheck','SyncTrackingCheck',
          'TargetingDecisionCheck','VPRActionSelectionCheck','VPRSyncPlusPolicyCheck','WeaveBudgetCheck','FightSim','VPRLogReplay')
        foreach($d in $suiteDirs){$null=New-Item -ItemType Directory -Force -Path "$repo/tests/$d"}
        $bin=(New-Item -ItemType Directory -Force -Path "$repo/bin/Release").FullName
        $names=@('ECommons.dll','RebornMaterial.dll','RotationSolver.deps.json','RotationSolver.dll','RotationSolver.json')
    } else {
        Copy-Item -LiteralPath "$PSScriptRoot/Invoke-EncounterReleaseChecks.ps1" -Destination $tools
        $bin=(New-Item -ItemType Directory -Force -Path "$repo/BossMod/bin/Release").FullName
        $names=@('BossModReborn.dll','BossModReborn.json','BossModReborn.pdb','RebornMaterial.dll')
    }
    $null=& git -C $repo init -q
    if($LASTEXITCODE -ne 0){throw 'Synthetic git init failed'}
    $null=& git -C $repo add tools
    if($LASTEXITCODE -ne 0){throw 'Synthetic git add failed'}
    $null=& git -C $repo -c user.name=fixture -c user.email=fixture@example.invalid commit -qm fixture
    if($LASTEXITCODE -ne 0){throw 'Synthetic git commit failed'}
    foreach($name in $names){[IO.File]::WriteAllText((Join-Path $bin $name),"synthetic $name")}
    if($Plugin -eq 'RSR'){
        $zdir=(New-Item -ItemType Directory -Force -Path "$bin/RotationSolver").FullName
        Compress-Archive -LiteralPath @($names|ForEach-Object {Join-Path $bin $_}) -DestinationPath "$zdir/latest.zip"
        Run-Entrypoint 'intact' $true
        Run-Entrypoint 'wrong-source' $false
        Run-Entrypoint 'failed-test' $false
        Run-Entrypoint 'blm-boundary-fail' $false
        Run-Entrypoint 'blm-policy-fail' $false
        Run-Entrypoint 'mch-rate-fail' $false
        Run-Entrypoint 'mch-queen-fail' $false
        Run-Entrypoint 'mch-queen-short' $false
        Run-Entrypoint 'mch-heldout-fail' $false
        Run-Entrypoint 'mch-heldout-wrong' $false
        Run-Entrypoint 'ranged-receipt-fail' $false
        Run-Entrypoint 'mch-diagnostics-fail' $false
        Run-Entrypoint 'mch-diagnostic-receipt-fail' $false
        Run-Entrypoint 'target-only-authority-fail' $false
        # Mutate only the temporary synthetic fixture, commit each source variant
        # so source identity validation cannot obscure the missing/duplicate gate.
        $entryPath=Join-Path $repo 'tools/verification/Invoke-RotationReleaseChecks.ps1'
        $savedEntry=[IO.File]::ReadAllText($entryPath)
        $gateLine=[regex]::Match($savedEntry,"(?m)^    Invoke-Gate 'TargetOnly-ordinary-authority'.*$").Value
        if(!$gateLine){throw 'Missing TargetOnly gate line in synthetic mutation fixture'}
        foreach($case in 'missing-target-only-gate','duplicate-target-only-gate'){
            $replacement=if($case -eq 'missing-target-only-gate'){''}else{$gateLine+"`n"+$gateLine}
            [IO.File]::WriteAllText($entryPath,$savedEntry.Replace($gateLine,$replacement))
            $null=& git -C $repo add tools
            if($LASTEXITCODE -ne 0){throw 'Synthetic gate mutation git add failed'}
            $null=& git -C $repo -c user.name=fixture -c user.email=fixture@example.invalid commit -qm $case
            if($LASTEXITCODE -ne 0){throw 'Synthetic gate mutation commit failed'}
            Run-Entrypoint $case $false
        }
        [IO.File]::WriteAllText($entryPath,$savedEntry)
        $null=& git -C $repo add tools
        if($LASTEXITCODE -ne 0){throw 'Synthetic restored git add failed'}
        $null=& git -C $repo -c user.name=fixture -c user.email=fixture@example.invalid commit -qm restore-target-only-gate
        if($LASTEXITCODE -ne 0){throw 'Synthetic gate restoration commit failed'}
        Run-Entrypoint 'delayed-target-fail' $false
        Run-Entrypoint 'failed-world-prefix' $false
        Run-Entrypoint 'failed-vpr-prefix' $false
        Run-Entrypoint 'failed-vpr-chain-outcomes' $false
        Run-Entrypoint 'failed-vpr-chain-mutations' $false
        # Last case mutates input bytes; no further success run on changed files.
        Run-Entrypoint 'changed-dll' $false
        Remove-Item -LiteralPath "$repo/tests/ActionExecutionTimingCheck"
        Run-Entrypoint 'missing-inventory' $false
    }else{
        Run-Entrypoint 'intact' $true
        Run-Entrypoint 'stale-copy' $false
        Run-Entrypoint 'missing-data' $false 'actual-game-data'
        $sq=(New-Item -ItemType Directory -Force -Path "$testRoot/fake-sqpack").FullName
        $null=New-Item -ItemType Directory -Force -Path "$sq/ffxiv"
        [IO.File]::WriteAllText("$sq/ffxiv/000000.win32.index",'synthetic index')
        Run-Entrypoint 'intact' $true 'actual-game-data' $sq
        Run-Entrypoint 'profile-mismatch' $false 'actual-game-data' $sq
    }
    Write-Host "RESULT $script:completed entry point checks passed (synthetic tool commands, not native game verification)"
}finally{
    $env:GITHUB_SHA=$oldGithub; $env:DALAMUD_ARCHIVE_SHA256=$oldPin; $env:APPDATA=$oldAppData; $env:GITHUB_REF_TYPE=$oldRefType; $env:GITHUB_REF_NAME=$oldRefName
    Remove-Variable -Name __ReleaseIntegritySmoke -Scope Global -ErrorAction SilentlyContinue
    $resolved=[IO.Path]::GetFullPath($testRoot)
    $parent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if($resolved.StartsWith($parent,[StringComparison]::OrdinalIgnoreCase) -and
       [IO.Path]::GetFileName($resolved).StartsWith('ffxiv-release-entry-',[StringComparison]::Ordinal)){
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }else{throw 'Unsafe temp cleanup target'}
}
