# PCMRP Companion Releases

[![Build and verify](https://github.com/Echo-Scorpion/pcmrp-companion-releases/actions/workflows/checks.yml/badge.svg)](https://github.com/Echo-Scorpion/pcmrp-companion-releases/actions/workflows/checks.yml)

Companion Releases is a Windows desktop application and a portable command line for reviewing [PCMRP Companion](https://github.com/Echo-Scorpion/pcmrp-companion) releases. It checks a signed desktop and service together, keeps the trial you are testing pinned and lets you rehearse delivery and recovery with disposable files.

**Alpha preview.** The Windows console can review a private plan and, after explicit operator confirmation, sign an order. The desktop interface remains a review and rehearsal tool. The optional public CI check reads GitHub. No command uploads an order, installs an update or starts a deployment.

![Reviewing an isolated upgrade in Companion Releases](docs/practice.png)

## Start with a rehearsal

On Windows with the .NET 10 SDK and PowerShell 7, run these commands from the repository root.

```powershell
dotnet restore Companion.slnx --locked-mode
dotnet build Companion.slnx -c Release --no-restore
dotnet test tests/Tests.csproj -c Release --no-build
dotnet run --project src/Desktop -c Release --no-build -- --practice
```

Choose **Service upgrade**, review the practice pair and run it. Try **Older desktop cannot sign in** to see a rollback that preserves work saved after backup. In **Receipts**, reopen an interrupted exercise and reconcile the original operation. Practice files live in the current user's local application data under `CompanionReleasesPreview/Exercises`.

## What you can check

| View | What it establishes |
| --- | --- |
| Package review | Signed records, version progression, installer length, desktop and service hashes and every archived service member. It never executes an installer. |
| Windows checks | Match a private [evidence index](docs/evidence.md) to the two signed records. For a staged release, review eight laptop reports and see which live checks remain after approval. |
| Trial inbox | One pin and one waiting trial. Open a trusted watch profile and choose whether to check every two minutes while the app is open. |
| Source checks | Read the current public main revision and inspect both GitHub workflows on demand. For offline reports, try [a passing example](examples/source.json) and [a held example](examples/hold.json). The examples are fictional. A skipped job or mismatched commit blocks a source pass. |
| Rehearse release | Try a desktop fix, service replacement, unverified backup, sign-in failure, incomplete distribution, missing workstation receipt or interrupted service write. |
| Receipts | Read the last recorded state and distinguish verified, recovered, held and partially delivered practice jobs. |

The [offline review profile](docs/protocol.md) and [trial inbox guide](docs/inbox.md) describe inputs and trust limits. Open local profiles only from a trusted operator. Do not commit profiles, real packages, records, logs or recovery files.

## Use the console

The .NET 10 command line works on Linux and Windows. These examples use PowerShell.

```powershell
dotnet run --project src/Cli -c Release --no-build -- source examples/source.json
$practice = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
dotnet run --project src/Cli -c Release --no-build -- prepare $practice
```

Open the [VM Updater](https://github.com/Echo-Scorpion/pcmrp-companion-vm-updater) checkout on the **same development computer**. With that solution built, use the folder returned above.

```powershell
dotnet run --project src/Updater -c Release --no-build -- run $practice
dotnet run --project src/Updater -c Release --no-build -- status $practice
```

A second `run` returns the original operation. Try `prepare` with a new folder and an extra `unchanged` argument to keep the original service in place. Each rehearsal creates short-lived test identities in memory. No test credential is installed. Rehearsal uses inert files and a simulated workstation.

Run `dotnet run --project src/Cli -c Release --no-build -- github` to check public workflows. Use [the source guide](docs/source.md) to interpret a hold. The `evidence PROFILE INDEX` command checks a private local index against a newly inspected pair. It always leaves release authorization off.

Use `--help` for the full command list. Exit 0 indicates command success, 1 indicates rejected input or a processing error, 2 indicates incorrect usage and 3 indicates an evidence review, a held source report, a GitHub hold or an exercise without verified delivery.

## Review a handoff

Use `prepare-cache PLAN NEW_FOLDER` to stage the [seven release files](docs/protocol.md#prepare-the-large-files-before-approval) in a new private Windows folder before approval. The cached files cannot start a release.

Read the [operator handoff guide](docs/handoff.md) before using `review-handoff PLAN` or `sign-handoff PLAN SHA256 NEW`. A held plan returns exit code 3 and has no decision fingerprint. Signing requires an interactive Windows console, a separately enrolled certificate and the exact reviewed selection. The resulting files still require a trusted receiver, a qualified site integration and an explicit release decision.

## Engineering checks

Windows CI runs the desktop interaction harness using a temporary folder. Run it locally after building with `dotnet run --project tools/DesktopChecks -c Release --no-build -- artifacts/screens examples/source.json examples/hold.json`. Portable tests run on Windows and Linux. Hosted CI uses synthetic examples without employee credentials or access to a production target.

Run `./tools/Test-Interop.ps1 -UpdaterRoot ../pcmrp-companion-vm-updater` with the [pinned updater revision](https://github.com/Echo-Scorpion/pcmrp-companion-vm-updater/tree/77e2375560687a85991759378366e1869adbc325). Windows CI compares the shared source files byte for byte and exercises the two separate compiled tools. The check covers retained and changed services, backup refusal, rollback after a later save, incomplete distribution, refusal of practice credentials by preflight and replay of the original operation.

Read [AGENTS.md](AGENTS.md) and the [protocol](docs/protocol.md) before contributing. The [Apache License 2.0](LICENSE) covers this project. See [NOTICE](NOTICE).
