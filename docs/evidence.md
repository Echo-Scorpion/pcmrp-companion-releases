# Windows evidence

Start in **Package review**. The two signatures, file lists and digests must check out before an index can be displayed. Open **Windows checks** to see the remaining work. Choose an operator-created index or supply it with the console command `evidence PROFILE INDEX`. In an operator's private local copy of the application, placing `review.local.json` and `evidence.local.json` beside the desktop executable enables the **Check saved pair** shortcut. Keep these files out of distributed packages.

## Private index

This example shows the shape only. The placeholders deliberately fail validation. Review the source and earlier acceptance records first. The snapshot time identifies when the index was assembled. Keep original observation times in the referenced files.

```json
{
  "schema": "companion-local-evidence-1",
  "baselineSha256": "<SHA-256 of retained stable envelope>",
  "candidateSha256": "<SHA-256 of candidate envelope>",
  "sourceRevision": "<full source commit of this build>",
  "testedRevision": null,
  "mergedRevision": null,
  "capturedUtc": "2026-01-05T15:00:00Z",
  "observations": [
    {
      "id": "directUpgrade",
      "state": "partial",
      "note": "Profile data reopened. The offline restart check remains open.",
      "file": "observations/upgrade.json",
      "sha256": "<SHA-256 of reviewed observation>"
    }
  ]
}
```

Use uppercase SHA-256 and full lowercase commit IDs. Use `null` where a tested or merged revision is not known. Observations refer to existing regular local files up to 16 MiB. Relative paths resolve from the index directory. Treat the index like a trusted review profile. Never open one supplied by an unknown party.

The application checks the signed record selection and hashes each supporting file. `recorded` is a prior observation, `partial` identifies a limited result and `blocked` describes a known obstacle. An omitted check stays open. Each ID can occur once. A missing or changed attachment overrides the recorded result. A file used by two checks is counted once. This is a local record of evidence, with no independent attestation of the claims or their freshness.

## Laptop rehearsal

For a staged service replacement, use `"schema": "companion-staged-evidence-1"` in the same index shape and `"upgradeRoute": "staged"` in the [handoff plan](handoff.md). Record each report once. For example, let the observation with ID `recovery` reference `receipts/recovery.bin`. Use its exact digest for both the observation and the plan's `receiptSha256.recovery`. All eight reports must be distinct. Keep evidence private and include any failures and skips. An incomplete check remains open or partial.

| ID | Include in the report |
| --- | --- |
| `sourceChecks` | Frozen source, reviewed merge and test results on that exact revision |
| `publisher` | Signed pair, publisher, installer, prior package, manifest comparison and reviewed service procedure |
| `desktopLifecycle` | Fresh setup, direct upgrade from stable, enrollment, settings, updater deferral, offline and interrupted retry |
| `priorCompatibility` | Earlier client and service baseline, earlier client behavior against the proposed service, permissions and reopened work after restore |
| `candidateCompatibility` | Candidate client on the same isolated records, access, saved work and recovered state |
| `recovery` | Interrupted migration and retry, timed restore, declined decisions, duplicate requests and preservation of later work |
| `affectedWorkflows` | Changed employee workflows, permission boundaries and applicable device results |
| `operatorReview` | Independent assessment of the observations and recovery plan. Distinguish technical evidence from the owner's release decision. |

The Windows checks page keeps live sign-in pending for both exact desktop versions. After approved activation, the service host must verify both connections and reopening saved work through the real gateway before distributing the update. Keep simulated results labeled. A staging report cannot satisfy those live checks.

## Original check identifiers

For the original `reviewed` and `unchanged` routes use `companion-local-evidence-1` and retain the existing 16 observations.

| ID | Evidence to retain |
| --- | --- |
| source | Exact build source, merge and required source checks |
| files | Signed release selection and independent manifest review |
| upgradeRoute | Service procedure, dependencies and recovery path |
| baselineClient | Prior enrolled desktop using the prior service |
| priorClient | Prior enrolled desktop using the new service |
| cleanSetup | New installation and first use |
| directUpgrade | Upgrade of the existing profile and retained work |
| newClient | New enrolled desktop using the new service |
| updater | Offline, interrupted and retried update behavior |
| migration | Isolated migration, interruption and retry |
| recovery | Backup, restore, time and reconciliation of later writes |
| newRecovered | Already-upgraded profile using the recovered service |
| oldRecovered | Prior desktop using the recovered service |
| mixedRecovery | Both clients on one recovered state |
| workflows | Employee permissions and affected tasks or equipment |
| review | Independent operator review |

An index never constitutes an authenticated release instruction. A changed package needs its own selection and review. Even a complete index returns `ReviewOnly` and exit code 3. Production and safe disconnect remain disabled.
