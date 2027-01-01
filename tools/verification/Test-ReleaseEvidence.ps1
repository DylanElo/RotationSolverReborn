# Fast, no native build / no game / no GitHub credentials.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/ReleaseEvidence.ps1"
$testRoot=[IO.Directory]::CreateTempSubdirectory('ffxiv-release-evidence-').FullName
$oldPin=$env:DALAMUD_ARCHIVE_SHA256
$passed=0
function Pass([string]$Name){$script:passed++;Write-Host "PASS $Name"}
function Reject([string]$Name,[scriptblock]$Run){
    $rejected=$false
    try{& $Run|Out-Null}catch{$rejected=$true}
    if(!$rejected){throw "Expected rejection: $Name"}
    Pass $Name
}
function Check([string]$Name,[bool]$Ok){if(!$Ok){throw "FAIL $Name"};Pass $Name}
function ZipMembers([string]$Path,[object[]]$Members){
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::Open($Path,[IO.Compression.ZipArchiveMode]::Create)
    try{
        foreach($m in $Members){
            $entry=$zip.CreateEntry($m.name)
            $stream=$entry.Open()
            try{$bytes=[Text.Encoding]::UTF8.GetBytes($m.text);$stream.Write($bytes,0,$bytes.Length)}
            finally{$stream.Dispose()}
        }
    }finally{$zip.Dispose()}
}
try{
    $bin=(New-Item -ItemType Directory -Path (Join-Path $testRoot 'bin')).FullName
    $artifacts=@(
       @{name='Plugin.dll';text='compiled bytes'},
       @{name='Plugin.json';text='manifest'},
       @{name='Dependency.dll';text='dependency bytes'}
    )
    foreach($a in $artifacts){[IO.File]::WriteAllText((Join-Path $bin $a.name),$a.text)}
    $files=@(Get-ReleaseFileSnapshot $bin @($artifacts.name))
    $good=Join-Path $testRoot 'good.zip';ZipMembers $good $artifacts
    $verified=Assert-ReleaseZip $good $files
    Check 'exact ZIP matches all tested files and package SHA' ($verified.sha256 -ceq (Get-ReleaseFileRecord $good).sha256)
    Assert-ReleaseFileSnapshot $bin $files;Pass 'exact build snapshot'
    [IO.File]::WriteAllText((Join-Path $bin 'Plugin.dll'),'changed after test')
    Reject 'DLL replaced after validation' {Assert-ReleaseFileSnapshot $bin $files}
    [IO.File]::WriteAllText((Join-Path $bin 'Plugin.dll'),'compiled bytes')
    $bad=Join-Path $testRoot 'wrong.zip'
    ZipMembers $bad @($artifacts[0],$artifacts[1],@{name='Dependency.dll';text='wrong'})
    Reject 'wrong dependency bytes in ZIP' {Assert-ReleaseZip $bad $files}
    $missing=Join-Path $testRoot 'missing.zip';ZipMembers $missing @($artifacts[0],$artifacts[1])
    Reject 'missing package member' {Assert-ReleaseZip $missing $files}
    $extra=Join-Path $testRoot 'extra.zip';ZipMembers $extra @($artifacts+@{name='unverified.dll';text='new'})
    Reject 'unverified package member' {Assert-ReleaseZip $extra $files}
    $duplicate=Join-Path $testRoot 'duplicate.zip';ZipMembers $duplicate @($artifacts+$artifacts[0])
    Reject 'duplicate ZIP member' {Assert-ReleaseZip $duplicate $files}
    $caseDuplicate=Join-Path $testRoot 'case-duplicate.zip';ZipMembers $caseDuplicate @($artifacts+@{name='plugin.DLL';text='case alias'})
    Reject 'case-colliding ZIP alias' {Assert-ReleaseZip $caseDuplicate $files}
    $nested=Join-Path $testRoot 'nested.zip';ZipMembers $nested @($artifacts+@{name='nested/Plugin.dll';text='path'})
    Reject 'nonflat package entry' {Assert-ReleaseZip $nested $files}
    $traversal=Join-Path $testRoot 'traversal.zip';ZipMembers $traversal @($artifacts+@{name='../Plugin.dll';text='path escape'})
    Reject 'ZIP path traversal member' {Assert-ReleaseZip $traversal $files}
    Reject 'duplicate requested source name' {Get-ReleaseFileSnapshot $bin @('Plugin.dll','PLUGIN.DLL')}
    Reject 'source path escape' {Get-ReleaseFileSnapshot $bin @('../Plugin.dll')}
    Reject 'source missing exact artifact' {Get-ReleaseFileSnapshot $bin @('Missing.dll')}

    $env:DALAMUD_ARCHIVE_SHA256=''
    Check 'unconfigured vendor SHA remains explicitly unpinned' (!(Assert-DalamudArchive $good).pinVerified)
    $env:DALAMUD_ARCHIVE_SHA256=(Get-ReleaseFileRecord $good).sha256
    Check 'configured actual vendor SHA verified' ((Assert-DalamudArchive $good).pinVerified)
    $env:DALAMUD_ARCHIVE_SHA256='0'*64
    Reject 'wrong vendor archive pin rejected' {Assert-DalamudArchive $good}

    $snap=[ordered]@{
        source=[ordered]@{commit='a'*40;tree='b'*40}
        profile='no-game-data';testedDllSha256=($files|Where-Object name -eq 'Plugin.dll').sha256
    }
    $names=@('compiled-policy','replay')
    $results=@(@{name='compiled-policy';exitCode=0},@{name='replay';exitCode=0})
    $receipt=New-ReleaseGateResult $snap $names $results
    Assert-ReleaseGateResult $snap $receipt $names;Pass 'matching exact-source gate receipt'
    Reject 'omitted required test gate' {New-ReleaseGateResult $snap $names @($results[0])}
    Reject 'duplicate gate result masks missing gate' {New-ReleaseGateResult $snap $names @($results[0],$results[0])}
    Reject 'duplicate expected inventory' {New-ReleaseGateResult $snap @('compiled-policy','compiled-policy') @($results[0],$results[0])}
    Reject 'failed gate result cannot pass' {New-ReleaseGateResult $snap $names @($results[0],@{name='replay';exitCode=7})}
    $receipt.testedDllSha256='0'*64
    Reject 'receipt attests a different DLL' {Assert-ReleaseGateResult $snap $receipt $names}
    $receipt=New-ReleaseGateResult $snap $names $results;$receipt.profile='actual-game-data'
    Reject 'no-game-data receipt cannot claim actual-data profile' {Assert-ReleaseGateResult $snap $receipt $names}
    $receipt=New-ReleaseGateResult $snap $names $results;$receipt.source=[ordered]@{commit='c'*40;tree='b'*40}
    Reject 'wrong commit receipt rejected' {Assert-ReleaseGateResult $snap $receipt $names}
    $receipt=New-ReleaseGateResult $snap $names $results;$receipt.source=[ordered]@{commit='a'*40;tree='c'*40}
    Reject 'wrong tree receipt rejected' {Assert-ReleaseGateResult $snap $receipt $names}
    Write-Host "RESULT $passed artifact/evidence checks passed; synthetic files only"
}finally{
    $env:DALAMUD_ARCHIVE_SHA256=$oldPin
    # Only remove the unique temporary directory created above, never the repository.
    $resolved=[IO.Path]::GetFullPath($testRoot)
    $parent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if($resolved.StartsWith($parent,[StringComparison]::OrdinalIgnoreCase) -and
       [IO.Path]::GetFileName($resolved).StartsWith('ffxiv-release-evidence-',[StringComparison]::Ordinal)){
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }else{throw 'Unsafe temp cleanup target'}
}
