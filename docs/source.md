# Reading source status

**Read public GitHub checks** and `companion-review github` query the public [Companion repository](https://github.com/Echo-Scorpion/pcmrp-companion). This is the optional network operation. It is separate from the local inbox. CI tests the reader with synthetic HTTP responses.

The reader sends anonymous, fixed-destination GET requests to GitHub's public API. It reads the [main reference](https://docs.github.com/en/rest/git/refs#get-a-reference), the newest [workflow runs](https://docs.github.com/en/rest/actions/workflow-runs#list-workflow-runs-for-a-workflow) and the [jobs for each specific attempt](https://docs.github.com/en/rest/actions/workflow-jobs#list-jobs-for-a-workflow-run-attempt). It reads the branch again at the end. No package file, profile content, selected revision or access token is included. It does not follow redirects, trigger runs, publish content or contact a private service.

## Interpret a result

- Source checks use the newest `push` run of `checks.yml` on `main`. The standard five-job workflow and its proposed seven-job split are recognized.
- Extended checks use the newest manual `extended.yml` run on `main`. The full frontend and Windows checks must both be present.
- Both groups must match the same branch revision. Job identity, attempt, revision, name, completion and conclusion must agree. Unknown jobs and skipped, missing or failed jobs hold the result. A changed main revision or incomplete response makes the check unavailable. Refresh after a change or temporary API failure.
- Elapsed seconds use GitHub's run creation and update times. The difference includes queueing and can include a retry. It is a snapshot, with no production timing claim. On a rerun, read again after completion.
- A successful public check is source evidence only. It cannot identify a private build, displace a pinned trial or authorize a deployment.

## Offline examples

Open `examples/source.json` and `examples/hold.json` from **Source checks**. These examples use the separate `pcmrp-source-readiness-1` contract. The reader requires `synthetic` to be true and both `installer_verified` and `production_authorized` to be false. The example has seven source jobs and two extended jobs. Exact merged and tested revisions must match for a pass. Open Windows work stays separate.
