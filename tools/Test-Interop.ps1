#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $UpdaterRoot,
    [switch] $SkipBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$desk = Split-Path -Parent $PSScriptRoot
$vm = (Resolve-Path -LiteralPath $UpdaterRoot).Path

function Test-SharedSource([string] $Left, [string] $Right) {
    if ((Get-FileHash -LiteralPath $Left).Hash -cne (Get-FileHash -LiteralPath $Right).Hash) {
        throw "Shared source differs in $(Split-Path -Leaf $Left). Review both projects."
    }
}

function Get-PracticeState([string] $Folder) {
    $target = Join-Path $Folder 'target'
    $rows = @(Get-ChildItem -LiteralPath $target -File -Recurse -Force | Sort-Object FullName | ForEach-Object {
        [ordered]@{
            name = [IO.Path]::GetRelativePath($target, $_.FullName)
            hash = (Get-FileHash -LiteralPath $_.FullName).Hash
            written = $_.LastWriteTimeUtc.Ticks
        }
    })
    if ($rows.Count -lt 6) { throw 'Incomplete practice target' }
    ConvertTo-Json -InputObject $rows -Compress
}

$protocol = @(Get-ChildItem -LiteralPath (Join-Path $desk 'src/Protocol') -File -Filter '*.cs')
$other = @(Get-ChildItem -LiteralPath (Join-Path $vm 'src/Protocol') -File -Filter '*.cs')
if (!$protocol.Count -or (Compare-Object -ReferenceObject $protocol.Name -DifferenceObject $other.Name)) {
    throw 'Protocol source lists differ'
}
foreach ($file in $protocol) {
    Test-SharedSource $file.FullName (Join-Path $vm "src/Protocol/$($file.Name)")
}
foreach ($file in 'Coordinator.cs', 'PracticeTarget.cs') {
    Test-SharedSource (Join-Path $desk "src/PracticeRunner/$file") (Join-Path $vm "src/Updater/$file")
}
if (!$SkipBuild) {
    foreach ($project in $desk, $vm) {
        Push-Location -LiteralPath $project
        try {
            dotnet restore Companion.slnx --locked-mode
            if ($LASTEXITCODE) { throw 'Locked restore failed' }
            dotnet build Companion.slnx --no-restore -c Release -v quiet
            if ($LASTEXITCODE) { throw 'Build failed' }
        } finally { Pop-Location }
    }
}

$client = Join-Path $desk 'src/Cli/bin/Release/net10.0/companion-review.dll'
$coordinator = Join-Path $vm 'src/Updater/bin/Release/net10.0/Companion.VmUpdater.dll'
$worker = Join-Path $vm 'src/Windows/bin/Release/net10.0-windows/Companion.VmWorker.dll'
$parent = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
$cases = [ordered]@{
    unchanged = 'Verified'
    changed = 'Verified'
    Backup = 'Held'
    Login = 'Recovered'
    Setup = 'Partial'
    Workstation = 'Partial'
}
foreach ($name in $cases.Keys) {
    $dir = Join-Path $parent $name
    $watch = [Diagnostics.Stopwatch]::StartNew()
    if ($name -ceq 'unchanged') { $null = dotnet $client prepare $dir unchanged }
    else { $null = dotnet $client prepare $dir }
    if ($LASTEXITCODE) { throw "Failed to prepare $name" }
    if ($name -ceq 'changed') {
        $identity = Get-Content -LiteralPath (Join-Path $dir 'trust.json') -Raw | ConvertFrom-Json
        $inbox = Join-Path $dir 'inbox'
        $proof = Get-Content -LiteralPath (Join-Path $inbox 'evidence.json') -Raw | ConvertFrom-Json
        $receiver = Join-Path $dir 'receiver.local.json'
        @{
            publisherSha256 = $identity.publisherSha256
            operatorSha256 = $identity.operatorSha256
            destination = 'fictional-stable'
            currentRecord = 'target/current.json'
            reviewedManifestSha256 = $proof.reviewedManifestSha256
        } | ConvertTo-Json | Set-Content -LiteralPath $receiver -Encoding utf8NoBOM
        $snapshot = Get-PracticeState $dir
        $message = dotnet $coordinator preflight $receiver $inbox 2>&1
        if ($LASTEXITCODE -ne 1 -or "$message" -notmatch 'Wrong operation scope' -or
            (Test-Path -LiteralPath (Join-Path $dir 'receipt.json')) -or
            $snapshot -cne (Get-PracticeState $dir)) {
            throw 'A practice approval must be refused without effects by connected preflight'
        }
    }
    if ($name -in 'changed', 'unchanged') {
        if ($IsWindows) { $null = dotnet $worker --console $dir }
        else { $null = dotnet $coordinator run $dir }
    } else { $null = dotnet $coordinator run $dir $name }
    $result = $LASTEXITCODE
    $expected = if ($cases[$name] -eq 'Verified') { 0 } else { 3 }
    if ($result -ne $expected) { throw "Unexpected exit code for $name" }
    $receipt = dotnet $coordinator status $dir | ConvertFrom-Json
    if ($LASTEXITCODE) { throw 'Receipt read failed' }
    $journal = Join-Path $dir 'receipt.json'
    $before = (Get-FileHash -LiteralPath $journal).Hash
    $targetBefore = Get-PracticeState $dir
    $repeat = dotnet $coordinator run $dir | ConvertFrom-Json
    if ($LASTEXITCODE -ne $expected -or !$receipt.OperationId -or $repeat.OperationId -cne $receipt.OperationId -or
        $repeat.Status -cne $receipt.Status -or $targetBefore -cne (Get-PracticeState $dir) -or
        $receipt.Status -cne $cases[$name] -or $receipt.ProductionAuthorized -ne $false -or
        $receipt.SafeToDisconnect -ne $false -or $before -cne (Get-FileHash -LiteralPath $journal).Hash) {
        throw "Incorrect status, unsafe flags or repeated effects for $name"
    }
    if ($name -eq 'Login' -and (Get-Content -Raw -LiteralPath (Join-Path $dir 'target/work.txt')) -cne 'Saved BOM | revision 4') {
        throw 'A save after backup was lost'
    }
    [pscustomobject]@{
        Exercise = $name
        Result = $receipt.Status
        JournalEvents = $receipt.Events.Count
        SecondsIncludingReplay = [Math]::Round($watch.Elapsed.TotalSeconds, 2)
    }
}
Write-Host 'Verified six inert handoffs. No connected operation was run.'
