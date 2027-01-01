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
        elseif($a[1] -like '*SyncTrackingCheck*'){$out=Join-Path $global:__ReleaseIntegritySmoke.repo 'tests/SyncTrackingCheck/bin/Release/net10.0/SyncTrackingCheck.dll'}
        else{$out=Join-Path $global:__ReleaseIntegritySmoke.repo 'tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll'}
        $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $out)
        [IO.File]::WriteAllText($out,'synthetic compiled replay runner')
    }
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'changed-dll' -and $a[0] -eq 'run'){
        [IO.File]::WriteAllText((Join-Path $global:__ReleaseIntegritySmoke.repo 'bin/Release/RotationSolver.dll'),'mutated after checks began')
    }
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'failed-test' -and $a[0] -eq 'run'){$global:LASTEXITCODE=7}
    Write-Output 'synthetic native CLI response'
}
function python {
    $a=@($args); $global:__ReleaseIntegritySmoke.toolCalls.Add("python $($a -join ' ')")
    $global:LASTEXITCODE=0
    $ri=[Array]::IndexOf($a,'--report');$si=[Array]::IndexOf($a,'--source-commit')
    if($ri -ge 0 -and $si -ge 0){
        $sha=$a[$si+1]
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'wrong-source'){$sha='0'*40}
        if($a[0] -like '*verify_observation_contract.py*'){
            # Synthetic fixture independent of the actual Python runner; all expected
            # groups and correlated hashes must still be checked by the entry point.
            $all=@('MCH','VPR','SAM','BLM');$changed=@('VPR','SAM');$same=@('MCH','BLM')
            $spec=@{
                'pinned-C0-full'=@{jobs=$all;r=600000;h=174496;value='A'}
                'pinned-C0-historical'=@{jobs=$all;r=0;h=174496;value='B'}
                'current-unchanged-full'=@{jobs=$same;r=600000;h=174496;value='A'}
                'current-all-historical'=@{jobs=$all;r=0;h=174496;value='B'}
                'current-original-full-diagnostic'=@{jobs=$changed;r=600000;h=174496;value='C'}
                'C0-changed-random'=@{jobs=$changed;r=600000;h=0;value='D'}
                'C3-random'=@{jobs=$changed;r=600000;h=0;value='E'}
                'current-changed-random'=@{jobs=$changed;r=600000;h=0;value='E'}
            }
            $groups=@{};foreach($group in $spec.Keys){
                $groups[$group]=@{};foreach($job in $spec[$group].jobs){
                    $groups[$group][$job]=@{random=$spec[$group].r;historical=$spec[$group].h;sha256=$spec[$group].value*64}
                }
            }
            $groups['current-original-full-diagnostic'].SAM.sha256='64E1EC89B16E926A1E19DA0F478E668677E0A01A80F86BEFC059657F43539C2C'
            $groups['current-original-full-diagnostic'].VPR.sha256='663EA6736467F8072B28B0AC53124F34EBA81551B3EFDF7441D9F2DDA63D61B8'
            $rows=@{SAM=@{rows=600000;differences=0;c3Sha256='E'*64;candidateSha256='E'*64};VPR=@{rows=600000;differences=0;c3Sha256='E'*64;candidateSha256='E'*64}}
            $old=@{SAM=@{rows=600000;differences=140233;oldSha256='D'*64;candidateSha256='E'*64};VPR=@{rows=600000;differences=302717;oldSha256='D'*64;candidateSha256='E'*64}}
            $srcPaths=@('RotationSolver/RebornRotations/Magical/BLM_SyncPlus.cs','RotationSolver/RebornRotations/Melee/SAM_SyncPlus.cs','RotationSolver/RebornRotations/Melee/VPR_SyncPlus.cs','RotationSolver/RebornRotations/Ranged/MCH_SyncPlus.cs','RotationSolver/RebornRotations/Shared/SyncTracking.cs')
            $harnessPaths=@('tests/SyncTrackingCheck/Program.cs','tests/SyncTrackingCheck/Boundary.cs.txt','tests/SyncTrackingCheck/SyncTrackingCheck.csproj','tests/SyncTrackingCheck/verify_observation_contract.py','tests/SyncTrackingCheck/make_observation_oracle.py','tests/SyncTrackingCheck/observation-oracle/canonical-source-sha256.json','tests/SyncTrackingCheck/expected.txt','tests/SyncTrackingCheck/expected-historical-only.txt')
            $sources=@{C0=@{};C3=@{};candidate=@{};harness=@{}}
            foreach($group in 'C0','C3','candidate'){foreach($path in $srcPaths){$sources[$group][$path]='F'*64}}
            foreach($path in $harnessPaths){$sources.harness[$path]='F'*64}
            $tracking=Join-Path $global:__ReleaseIntegritySmoke.repo 'tests/SyncTrackingCheck/bin/Release/net10.0/SyncTrackingCheck.dll'
            $m=[ordered]@{schema=1;sourceCommit=$sha;pinnedCommit='a7918b8a5d9bc2e04e7bbee3b721648ade198df0';differences=@();dllSha256=(Get-ReleaseFileRecord $tracking).sha256;
                generatorSha256='F'*64;runnerSha256='F'*64;sourceHashes=$sources;groups=$groups;rowComparisons=$rows;intentionalOldDivergence=$old}
            if($global:__ReleaseIntegritySmoke.failureMode -eq 'observation-wrong-dll'){$m.dllSha256='0'*64}
            if($global:__ReleaseIntegritySmoke.failureMode -eq 'observation-wrong-source-hash'){$sources.harness['tests/SyncTrackingCheck/make_observation_oracle.py']='0'*64}
            if($global:__ReleaseIntegritySmoke.failureMode -eq 'observation-missing-group'){$groups.Remove('C3-random')}
            if($global:__ReleaseIntegritySmoke.failureMode -eq 'observation-unexpected-delta'){$rows.SAM.differences=1}
            if($global:__ReleaseIntegritySmoke.failureMode -eq 'observation-old-count'){$old.SAM.differences=140232}
            Write-ReleaseJson $a[$ri+1] $m
        }else{
            Write-ReleaseJson $a[$ri+1] ([ordered]@{sourceCommit=$sha;differences=@()})
        }
    }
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
       'observation-wrong-dll'='Observation contract report identity mismatch'
       'observation-wrong-source-hash'='Observation contract report source identity mismatch'
       'observation-missing-group'='Observation contract report group inventory mismatch'
       'observation-unexpected-delta'='Observation contract report exact comparison mismatch'
       'observation-old-count'='Observation contract report exact comparison mismatch'
       'failed-test'='Gate failed: ActionExecutionTimingCheck'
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
            Assert-Smoke 'RSR complete gate inventory' ($m.gates.Count -eq 42 -and @($m.gates|Where-Object {$_.name -ceq 'BmrPlanOccurrenceObservationCheck'}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'PhysicalShadowObservationCheck'}).Count -eq 1 -and @($script:toolCalls|Where-Object {$_ -like '*tests/PhysicalShadowObservationCheck*--*RotationSolver.dll*'}).Count -eq 1 -and @($script:toolCalls|Where-Object {$_ -like '*--source-commit*'}).Count -eq 4 -and
                @($m.gates|Where-Object {$_.name -ceq 'CandidatePurityCheck'}).Count -eq 1 -and
                @($m.gates|Where-Object {$_.name -ceq 'SyncTrackingCheck-compile'}).Count -eq 1 -and
                @($script:toolCalls|Where-Object {$_ -like '*verify_observation_contract.py*'}).Count -eq 1 -and
                @($script:toolCalls|Where-Object {$_ -like 'dotnet run*tests/SyncTrackingCheck*'}).Count -eq 0 -and
                $m.observationContractReport.sha256 -ceq (Get-ReleaseFileRecord (Join-Path $ev 'observation-contract-report.json')).sha256)
            $op=Join-Path $ev 'observation-contract-report.json'
            $savedObs=[IO.File]::ReadAllBytes($op);[IO.File]::WriteAllText($op,'tampered observation report')
            $obsRejected=$false
            try{ & "$repo/tools/verification/Assert-ReleasePromotion.ps1" -EvidenceDirectory $ev -ExpectedProfile 'offline-native-policy-and-replay-model' }catch{$obsRejected=$true}
            finally{[IO.File]::WriteAllBytes($op,$savedObs)}
            Assert-Smoke 'RSR publication rejects tampered observation report' $obsRejected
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
        $suiteDirs=@('ActionExecutionTimingCheck','BLMSyncPlusPolicyCheck','BmrPlanOccurrenceObservationCheck','BmrTimelineObservationCheck','CandidatePurityCheck','CommandHandlerCheck',
          'ConfigIpcThreadCheck','CountdownEndCheck','FinalKillCheck','MCHPlanFallbackCheck','MCHSyncPlusPolicyCheck','MCHSyncPolicyCheck',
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
        Run-Entrypoint 'observation-wrong-dll' $false
        Run-Entrypoint 'observation-wrong-source-hash' $false
        Run-Entrypoint 'observation-missing-group' $false
        Run-Entrypoint 'observation-unexpected-delta' $false
        Run-Entrypoint 'observation-old-count' $false
        Run-Entrypoint 'failed-test' $false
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
