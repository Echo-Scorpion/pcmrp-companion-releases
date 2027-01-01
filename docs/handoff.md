# Operator review and signed handoff

A trial includes both the desktop and the service. A successful trial never issues an order. Complete the [release procedure](https://github.com/Echo-Scorpion/pcmrp-companion/blob/main/docs/open-source/releases.md#trials-and-promotion) and obtain a separate decision for the verified pair, destination, window, recovery owner and stop conditions.

## Assemble the private plan

Prepare all evidence and workstation files before starting the approval clock. Keep the JSON plan, receipts, private configuration and final handoff out of source control. Relative paths resolve from the plan folder. Review every referenced file before opening the plan.

| Plan fields | What the operator verifies |
| --- | --- |
| `reviewProfile` | Path to the [private review profile](protocol.md#read-only-local-review) including the retained service archive in `previousService`. |
| `observations` | Path to the [Windows evidence index](evidence.md). All observations for the selected route must be recorded. The source, tested and merged commits must agree. |
| `receipts`, `receiptSha256` | A private directory and an object keyed by [Evidence.RequiredFor](../src/Protocol/Approval.cs). Each value is the uppercase SHA-256 of an independently reviewed file named after that check with the extension `.bin`. Each file is 1 byte to 16 MiB. |
| `stable`, `setup`, `setupSha256` | Paths to the final signed stable envelope and the shared workstation setup, plus the reviewed setup hash. Verify the publisher, helpers and enclosed desktop payload separately. |
| `operatorSha256`, `operatorPurpose` | SHA-256 of the enrolled approval certificate and its single critical purpose OID in the UUID arc `2.25`. Keep this identity separate from the publisher. |
| `destination`, `recoveryOwner`, `upgradeRoute` | Receiver destination, designated recovery owner and route. Choose `staged` for [two-stage service replacement](protocol.md#two-stages-for-service-replacements), `reviewed` for the original service replacement procedure or `unchanged` for a pinned service. |
| `windowEndUtc`, `expectedMinutes`, `recoveryMinutes`, `observationMinutes` | Absolute UTC end and positive integer budgets. Include transfer, client visits, verification and spare time to start. Ordinary orders retain the one-hour limit. A staged order with a longer reviewed window requires the extended signature described below. |
| `targetSha256`, `procedureSha256` | Distinct hashes of the receiver's destination file and reviewed procedure descriptor. Obtain these independently of the delivery. |

For example, a 180-minute staged window with 85 minutes of work, 70 for recovery and 15 for observation leaves under 10 minutes to sign, transfer the remaining files, verify them and take custody. Stage large files first. The operator reviews the exact end time, budgets and exclusive start cutoff. The desk selects the [extended signed scope](protocol.md#signed-distribution-supplement) only when the approved staged window exceeds one hour. Both tools must support it. A late start or changed window requires a new decision.

The staged route reuses the eight [laptop reports](evidence.md#laptop-rehearsal) for handoff. Each report must match the same named receipt in the plan. Both live sign-ins remain pending until after authorized service activation. The original routes require 16 observations and all 17 receipts, including two distinct native sign-ins. Check their actual contents and keep incomplete evidence on hold.

## Inspect before signing

```powershell
dotnet run --project src/Cli -c Release --no-build -- review-handoff $plan
```

The review lists holds and returns exit code 3 for incomplete evidence. Exit code 0 means the plan passed local file checks. Review the exact identities, deadline, route, stop conditions and recovery plan with the operator. The console checks the remaining budget again after reading the files and withholds the decision fingerprint if the clock moves backwards or the remaining time is insufficient. Only a complete review returns a decision fingerprint. Any change to the input plan or reviewed evidence requires fresh review.

## Sign only after authorization

Use an interactive Windows console and an existing private parent directory writable only by the operator, system and administrators. Select a **new** output folder. Use the exact decision digest from the completed review.

```powershell
dotnet run --project src/Cli -c Release --no-build -- sign-handoff $plan $digest $newPrivateFolder
```

Read the confirmation carefully. The signer requires a non-exportable signing-only user RSA key in CNG with at least 3072 bits. No private key is transferred. After confirmation the console takes Windows read handles on the plan, profile, observations, attachments, receipt files and selected payloads, including the retained service archive. It rechecks the inputs, copies the exact bytes, signs two linked records and writes the approval last, then releases the handles. Treat any interrupted output as incomplete. Keep the original approval clock even if the transfer is delayed.

The resulting folder is a signed order. Deliver it only to the approved receiver using the site's reviewed protected transport. The [distribution supplement](protocol.md#signed-distribution-supplement) binds the final setup, stable envelope, target and procedure to that order. Signing, copying and offline preflight cannot confirm that the VM has accepted responsibility. Require the separate live host acknowledgement before relying on an unattended rollout.
