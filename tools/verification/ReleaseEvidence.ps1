# Shared exact-file evidence helpers for fork CI. No game/runtime claims.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-ReleaseSource {
    param([Parameter(Mandatory)][string]$RepoRoot)
    $commit = (& git -C $RepoRoot rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $commit -notmatch '^[0-9a-f]{40}$') { throw 'Unable to resolve checked-out commit' }
    $tree = (& git -C $RepoRoot rev-parse 'HEAD^{tree}').Trim()
    if ($LASTEXITCODE -ne 0 -or $tree -notmatch '^[0-9a-f]{40}$') { throw 'Unable to resolve checked-out tree' }
    $dirty = & git -C $RepoRoot status --porcelain --untracked-files=no
    if ($LASTEXITCODE -ne 0 -or $dirty) { throw 'Tracked source differs from checked-out commit' }
    if ($env:GITHUB_SHA -and $env:GITHUB_SHA -cne $commit) { throw 'GITHUB_SHA does not identify checked-out source' }
    [ordered]@{ commit=$commit; tree=$tree }
}

function Get-ReleaseFileRecord {
    param([Parameter(Mandatory)][string]$Path)
    $item=Get-Item -LiteralPath $Path -ErrorAction Stop
    if ($item.PSIsContainer) { throw "Expected file: $Path" }
    [ordered]@{ name=$item.Name; bytes=$item.Length; sha256=(Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash }
}

function Assert-DalamudArchive {
    param([Parameter(Mandatory)][string]$Archive)
    $file=Get-ReleaseFileRecord $Archive
    $expected=$env:DALAMUD_ARCHIVE_SHA256
    if ($expected -and ($expected -notmatch '^[A-Fa-f0-9]{64}$' -or $expected.ToUpperInvariant() -cne $file.sha256)) {
        throw 'Downloaded Dalamud archive differs from configured SHA256'
    }
    [ordered]@{ archive=$file; pinVerified=[bool]$expected; pinSource=if($expected){'DALAMUD_ARCHIVE_SHA256'}else{'recorded, not pinned'} }
}

function Get-ReleaseFileSnapshot {
    param([Parameter(Mandatory)][string]$Directory,[Parameter(Mandatory)][string[]]$Names)
    $keys=[System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $records=@()
    foreach($name in $Names){
        if ([string]::IsNullOrWhiteSpace($name) -or $name -match '[/\\:]' -or $name -in '.', '..' -or !$keys.Add($name)){
            throw "Invalid or duplicate artifact name: $name"
        }
        $records+=Get-ReleaseFileRecord (Join-Path $Directory $name)
    }
    if (!$records.Count) {throw 'No artifact files'}
    @($records | Sort-Object { $_.name })
}

function Assert-ReleaseFileSnapshot {
    param([Parameter(Mandatory)][string]$Directory,[Parameter(Mandatory)][object[]]$Files)
    $actual=@(Get-ReleaseFileSnapshot $Directory @($Files | ForEach-Object { $_.name }))
    foreach($expected in $Files){
        $record=@($actual | Where-Object { $_.name -ceq $expected.name })
        if ($record.Count -ne 1 -or $record[0].bytes -ne $expected.bytes -or $record[0].sha256 -cne $expected.sha256) {
            throw "Tested artifact changed: $($expected.name)"
        }
    }
}

function Assert-ReleaseZip {
    param([Parameter(Mandatory)][string]$Package,[Parameter(Mandatory)][object[]]$Files)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $byName=[System.Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach($f in $Files){ $byName.Add([string]$f.name,$f) }
    $seen=[System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $zip=[IO.Compression.ZipFile]::OpenRead((Get-Item -LiteralPath $Package -ErrorAction Stop).FullName)
    try {
        foreach($entry in $zip.Entries){
            if (!$byName.ContainsKey($entry.FullName) -or !$seen.Add($entry.FullName)) {
                throw "Unexpected, non-flat or duplicate ZIP member: $($entry.FullName)"
            }
            $expected=$byName[$entry.FullName]
            $stream=$entry.Open()
            $sha=[Security.Cryptography.SHA256]::Create()
            try { $digest=([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-','') }
            finally { $sha.Dispose(); $stream.Dispose() }
            if ($entry.Length -ne $expected.bytes -or $digest -cne $expected.sha256) {
                throw "Package differs from tested artifact: $($entry.FullName)"
            }
        }
        if ($seen.Count -ne $byName.Count) { throw 'Package missing tested files' }
    } finally { $zip.Dispose() }
    Get-ReleaseFileRecord $Package
}

function New-ReleaseSnapshot {
    param([Parameter(Mandatory)][string]$RepoRoot,
          [Parameter(Mandatory)][string]$Directory,
          [Parameter(Mandatory)][string[]]$Names,
          [Parameter(Mandatory)][string]$PluginDll,
          [Parameter(Mandatory)][string]$DalamudArchive,
          [Parameter(Mandatory)][string]$DataProfile)
    $source=Get-ReleaseSource $RepoRoot
    $sdk=(& dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0 -or $sdk -cne '10.0.404') { throw "Expected SDK 10.0.404, found $sdk" }
    $files=@(Get-ReleaseFileSnapshot $Directory $Names)
    $dll=@($files | Where-Object {$_.name -ceq $PluginDll})
    if ($dll.Count -ne 1) { throw "Plugin DLL missing from expected artifact files: $PluginDll" }
    $locks=@()
    $lockPaths=@(& git -C $RepoRoot ls-files '*packages.lock.json' 'global.json')
    if($LASTEXITCODE -ne 0){throw 'Failed to enumerate tracked toolchain/package locks'}
    foreach($relative in $lockPaths){
        if($relative){
            $f=Get-ReleaseFileRecord (Join-Path $RepoRoot $relative)
            $locks+= [ordered]@{path=$relative;bytes=$f.bytes;sha256=$f.sha256}
        }
    }
    [ordered]@{
        schema=1
        source=$source
        lockFiles=$locks
        sdk=$sdk
        dalamud=(Assert-DalamudArchive $DalamudArchive)
        profile=$DataProfile
        pluginDll=$PluginDll
        testedDllSha256=$dll[0].sha256
        files=$files
    }
}

function New-ReleaseGateResult {
    param([Parameter(Mandatory)]$Snapshot,[Parameter(Mandatory)][string[]]$Required,[Parameter(Mandatory)][object[]]$Results)
    if ($Required.Count -eq 0 -or $Results.Count -ne $Required.Count -or @($Required | Sort-Object -Unique).Count -ne $Required.Count) {
        throw 'Incomplete test gate inventory'
    }
    foreach($name in $Required){
        $matching=@($Results | Where-Object {$_.name -ceq $name})
        if ($matching.Count -ne 1 -or $matching[0].exitCode -ne 0) {
            throw "Missing, duplicate or failed gate: $name"
        }
    }
    [ordered]@{
        schema=1; status='passed'; source=$Snapshot.source; profile=$Snapshot.profile
        testedDllSha256=$Snapshot.testedDllSha256
        gates=@($Results)
    }
}

function Write-ReleaseJson {
    param([Parameter(Mandatory)][string]$Path,[Parameter(Mandatory)]$Value)
    $Value | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $Path -Encoding utf8
}

function Assert-ReleaseGateResult {
    param([Parameter(Mandatory)]$Snapshot,[Parameter(Mandatory)]$GateResult,[Parameter(Mandatory)][string[]]$Required)
    if ($GateResult.schema -ne 1 -or $GateResult.status -cne 'passed' -or
        $GateResult.source.commit -cne $Snapshot.source.commit -or $GateResult.source.tree -cne $Snapshot.source.tree -or
        $GateResult.profile -cne $Snapshot.profile -or $GateResult.testedDllSha256 -cne $Snapshot.testedDllSha256){
        throw 'Gate receipt belongs to a different build, profile, or tested DLL'
    }
    $null=New-ReleaseGateResult $Snapshot $Required @($GateResult.gates)
}

function Complete-ReleaseEvidence {
    param([Parameter(Mandatory)][string]$RepoRoot,
          [Parameter(Mandatory)][string]$Directory,
          [Parameter(Mandatory)][string]$Package,
          [Parameter(Mandatory)]$Snapshot,
          [Parameter(Mandatory)]$GateResult,
          [Parameter(Mandatory)][string[]]$Required,
          [Parameter(Mandatory)][string]$GateReceiptPath)
    $current=Get-ReleaseSource $RepoRoot
    if($current.commit -cne $Snapshot.source.commit -or $current.tree -cne $Snapshot.source.tree){
        throw 'Source changed during validation'
    }
    Assert-ReleaseGateResult $Snapshot $GateResult $Required
    $diskReceipt=Get-Content -LiteralPath $GateReceiptPath -Raw|ConvertFrom-Json -AsHashtable
    Assert-ReleaseGateResult $Snapshot $diskReceipt $Required
    if (($diskReceipt | ConvertTo-Json -Depth 12 -Compress) -cne ($GateResult | ConvertTo-Json -Depth 12 -Compress)){
        throw 'Gate receipt file differs from completed gate result'
    }
    $receiptDirectory=Split-Path -Parent (Get-Item -LiteralPath $GateReceiptPath).FullName
    foreach($g in $diskReceipt.gates){
        if($g.Contains('log')){
            Assert-ReleaseFileSnapshot $receiptDirectory @($g.log)
        }
    }
    Assert-ReleaseFileSnapshot $Directory @($Snapshot.files)
    $bundle=Assert-ReleaseZip $Package @($Snapshot.files)
    [ordered]@{
      schema=1; source=$Snapshot.source; sdk=$Snapshot.sdk; dalamud=$Snapshot.dalamud; lockFiles=$Snapshot.lockFiles
      profile=$Snapshot.profile; scope='compiled-artifact and offline-gate evidence; not live gameplay'
      testedDll=$Snapshot.pluginDll; testedDllSha256=$Snapshot.testedDllSha256
      files=$Snapshot.files; package=$bundle; gateReceipt=(Get-ReleaseFileRecord $GateReceiptPath)
      gates=$GateResult.gates
      githubRunId=$env:GITHUB_RUN_ID; githubRunAttempt=$env:GITHUB_RUN_ATTEMPT
      githubRefType=$env:GITHUB_REF_TYPE; githubRefName=$env:GITHUB_REF_NAME
    }
}
