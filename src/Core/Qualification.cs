using Companion.Protocol;

namespace Companion.Releases;

// An offline index is trusted local operator input. None of its assertions can authorize a job.
public sealed record Observation(string Id, string State, string Note, string File, string Sha256);
public sealed record EvidenceIndex(string Schema, string BaselineSha256, string CandidateSha256,
    string SourceRevision, string? TestedRevision, string? MergedRevision, DateTimeOffset CapturedUtc,
    Observation[] Observations)
{
    public const string SchemaName = "companion-local-evidence-1";
}

public sealed record Finding(string Id, string Title, string State, string Detail);

public sealed record Qualification(string BaselineSha256, string CandidateSha256, string SourceRevision,
    string? TestedRevision, string? MergedRevision, DateTimeOffset CapturedUtc, int MatchedFiles, Finding[] Rows)
{
    public bool TestedMerge => Wire.Revision(TestedRevision) && SourceRevision == TestedRevision && TestedRevision == MergedRevision;
    public string Disposition => "ReviewOnly";
    public bool DeploymentAuthorized => false;
    public bool SafeToDisconnect => false;

    private static readonly (string Id, string Title, string Guidance)[] Checklist =
    [
        ("source", "Reviewed source", "Match the reviewed source, tested merge and required checks to the exact pair."),
        ("files", "Signed selection", "Match the publisher, installer, executable, service and manifest to both signed records."),
        ("upgradeRoute", "Service procedure", "Compare dependency locks, supported updates and the rehearsed recovery procedure."),
        ("baselineClient", "Prior client and service", "Sign in through the enrolled client, save a change and reopen it on the baseline."),
        ("priorClient", "Prior client, new service", "Use the unchanged prior signed client and the candidate service. Verify identity, permissions and saved work."),
        ("cleanSetup", "Clean installation", "Install and enroll the new desktop on isolated data. Check initial sign-in, permissions and restart."),
        ("directUpgrade", "Direct desktop upgrade", "Upgrade the existing profile. Preserve enrollment, work, settings, updater and shortcuts."),
        ("newClient", "New client and service", "Use the candidate signed desktop and packaged service with normal identity and certificate checks."),
        ("updater", "Update handling", "Exercise open windows, interrupted transfers, retry, offline use and recovery."),
        ("migration", "Data changes", "Interrupt and retry the isolated migration. Verify one application of each change."),
        ("recovery", "Service recovery", "Verify a fresh backup, time the full restore and reconcile writes after backup."),
        ("newRecovered", "Upgraded client after restore", "Reopen earlier and later work through the upgraded profile after service recovery."),
        ("oldRecovered", "Prior client after restore", "Sign in with the prior desktop after timed restoration and reopen retained work."),
        ("mixedRecovery", "Both versions after restore", "Prove compatibility of both clients with one recovered state. Check for lost or repeated writes."),
        ("workflows", "Affected workflows", "Check permissions, affected employee tasks and required physical equipment."),
        ("review", "Operator review", "Retain an independent decision on outstanding Windows evidence, service changes and recovery.")
    ];

    public static IEnumerable<Finding> Pending() =>
        Checklist.Select(x => new Finding(x.Id, x.Title, "open", x.Guidance));

    public static Qualification Read(Inspection selection, string indexPath)
    {
        var bytes = Artifacts.Read(indexPath);
        var data = Wire.Read<EvidenceIndex>(bytes);
        Wire.Require(data.Schema == EvidenceIndex.SchemaName && data.BaselineSha256 == selection.StableRecordSha256
            && data.CandidateSha256 == selection.CandidateRecordSha256, "Evidence belongs to a different signed selection.");
        Wire.Require(data.CapturedUtc.Offset == TimeSpan.Zero && data.CapturedUtc > DateTimeOffset.UnixEpoch
            && data.CapturedUtc <= DateTimeOffset.UtcNow, "Invalid evidence capture time.");
        Wire.Require(Wire.Revision(data.SourceRevision) && (data.TestedRevision == null || Wire.Revision(data.TestedRevision))
            && (data.MergedRevision == null || Wire.Revision(data.MergedRevision)), "Use full revision identifiers.");
        var folder = Path.GetDirectoryName(Path.GetFullPath(indexPath))!;
        var checks = new Dictionary<string, Observation>(StringComparer.Ordinal);
        foreach (var item in data.Observations)
        {
            Wire.Require(item is not null && Checklist.Any(x => x.Id == item.Id) && checks.TryAdd(item.Id, item)
                && item.State is "recorded" or "partial" or "blocked"
                && !string.IsNullOrWhiteSpace(item.Note) && item.Note.Length <= 600 && !item.Note.Any(char.IsControl)
                && !string.IsNullOrWhiteSpace(item.File) && Wire.Hash(item.Sha256), "Unexpected or incomplete evidence entry.");
        }
        var hits = new HashSet<string>();
        var rows = new List<Finding>();
        foreach (var (id, title, guidance) in Checklist)
        {
            if (!checks.TryGetValue(id, out var check))
            {
                rows.Add(new(id, title, "open", guidance));
                continue;
            }
            try
            {
                var file = Path.GetFullPath(check.File, folder);
                using var attachment = Artifacts.Open(file, 16L << 20);
                if (Wire.Digest(attachment) != check.Sha256)
                {
                    rows.Add(new(id, title, "changed", "The supporting file changed. Recheck this observation."));
                    continue;
                }
                hits.Add(check.Sha256);
                rows.Add(new(id, title, check.State, check.Note));
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                rows.Add(new(id, title, "unavailable", "The supporting file could not be verified. " + guidance));
            }
        }
        Wire.Require(Artifacts.Read(indexPath).SequenceEqual(bytes), "Evidence index changed during review.");
        return new(data.BaselineSha256, data.CandidateSha256, data.SourceRevision, data.TestedRevision,
            data.MergedRevision, data.CapturedUtc, hits.Count, [.. rows]);
    }
}
