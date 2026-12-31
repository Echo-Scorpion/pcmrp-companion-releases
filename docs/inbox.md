# Using the trial inbox

The inbox stages a complete release for review. It never invokes an installer, signs anything or publishes a record. Keep the source, cache and trusted profiles under the operator's exclusive control on local storage. On Windows, use a fixed drive. Use separate folders for release evidence and rehearsal output.

## Start with fictional data

From the checkout, after a Release build, run this example with PowerShell 7. It creates a new isolated folder. In this demonstration alone, the fixture generator supplies the publisher and the reviewed manifest.

```powershell
$homeDir = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
$demo = Join-Path $homeDir 'practice'
dotnet run --project src/Cli -c Release --no-build -- prepare $demo
if ($LASTEXITCODE) { throw 'Could not create the demo' }
$trust = Get-Content -LiteralPath (Join-Path $demo 'trust.json') -Raw | ConvertFrom-Json
$proof = Get-Content -LiteralPath (Join-Path $demo 'inbox/evidence.json') -Raw | ConvertFrom-Json
$profile = Join-Path $homeDir 'watch.local.json'
@{
  inbox = 'practice/inbox'
  baseline = 'practice/inbox/baseline.json'
  publisherSha256 = $trust.publisherSha256
  reviewedManifests = @($proof.reviewedManifestSha256)
} | ConvertTo-Json | Set-Content -LiteralPath $profile -Encoding utf8NoBOM
$profile
```

Open **Trial inbox**, choose **Open watch profile** and select the printed path. Pin the trial, close the preview and reopen the same profile to see the saved pin. Polling requires a new opt-in after closing the app. It checks on resume and at two-minute intervals while running. No system task is created. An automatic scan checks the signed records, ownership, presence, file lengths and modification times. Changes trigger full verification. This fast scan cannot prove byte identity for an unchanged timestamp. Explicit checks, new downloads, changes to the selection and opening a staged review verify the actual bytes.

## Trusted inputs

The profile is a private JSON file. Relative paths resolve from it. The **baseline** is an independently verified previous stable record. The **publisherSha256** value identifies the trusted release certificate. **reviewedManifests** lists the approved service manifest hashes, including a retained service. Use uppercase SHA-256 hex from independent records. Do not establish trust from an incoming delivery.

Have the local transfer process provide `installer.bin`, `desktop.bin` and `service.zip` before atomically publishing `candidate.json`. Keep the incoming files unchanged for the transfer.

If the local operator already has a frozen review profile, the optional watch profile field `sourceFiles` accepts the same three trusted paths as the [artifacts object](protocol.md). This allows existing files to keep their original names. The signed candidate record is still read from `inbox/candidate.json`. The optional `previousService` object works as in the review profile. **Review staged pair** verifies that retained service archive and shows the file and dependency comparison. A private `watch.local.json` beside the desktop executable enables **Stage saved pair**. Staging consumes local disk space and never runs setup.

The inbox checks the publisher, version and selected manifest, copies into a temporary directory, verifies every file, rechecks the source record and commits the queue. It holds conflicting bytes under the same version. A missing transfer leaves the previous pin available. An untrusted or inconsistent record pauses checks until reviewed.

The desktop cache lives under `CompanionReleasesPreview/Cache` in local application data. A cache is dedicated to one profile filename, publisher and baseline. A pin identifies the exact record, independent of any newer waiting trial. After a verified stable change, review a new profile with a new filename to start a separate cache. Retain the previous evidence. If a staged file changes, preserve the affected folder, investigate and use a fresh cache to restage trusted bytes. Unrecognized folders are never adopted.

## Command line

Use an empty, dedicated cache outside the source. This example has its own queue, separate from the desktop application's cache.

```powershell
$cache = Join-Path $homeDir 'cache'
$queue = dotnet run --project src/Cli -c Release --no-build -- refresh $profile $cache | ConvertFrom-Json
$queue
$digest = $queue.Waiting.RecordSha256
dotnet run --project src/Cli -c Release --no-build -- pin $profile $cache $digest
dotnet run --project src/Cli -c Release --no-build -- queue $profile $cache
dotnet run --project src/Cli -c Release --no-build -- unpin $profile $cache $digest
```

The `scan` command checks for changes without routinely hashing every unchanged file. The `staged` command fully verifies the selected release and compares the prior service when configured. Both take the same two arguments as `queue`.

Recheck the displayed digest before changing a selection. Concurrent changes are held for review. A queue entry confirms a staged selection. It says nothing about the installed desktop or the current live baseline.
