using System.Windows;
using Companion.Protocol;
using Companion.Releases;

namespace Companion.Desktop;

public partial class MainWindow
{
    private SourceReport? report;
    private SourceSnapshot? liveSource;
    private string? sourceError;

    private Task FetchPublicAsync() => DoAsync("Reading the public GitHub workflows on main...", async () =>
    {
        report = null;
        liveSource = await publicChecks(shutdown.Token);
        sourceError = null;
        SourcePage();
    }, error =>
    {
        liveSource = null;
        sourceError = error;
        SourcePage();
    });

    private void ShowSource(object sender, RoutedEventArgs e) => SourcePage();

    public Task ReadReportAsync(string path) => DoAsync("Checking source evidence...", async () =>
    {
        liveSource = null;
        sourceError = null;
        report = await Task.Run(() => SourceReport.Parse(Artifacts.Read(path)));
        SourcePage();
    }, error =>
    {
        report = null;
        SourcePage();
        Notice("Report rejected", error, "Alert");
    });

    private void SourcePage()
    {
        var fetch = ActionButton(liveSource == null ? "Read public GitHub checks" : "Refresh from GitHub",
            async () => await FetchPublicAsync(), true);
        var load = ActionButton("Open example report", async () =>
        {
            var path = Pick("Select a source readiness report");
            if (path != null) await ReadReportAsync(path);
        });
        if (liveSource is { } snapshot)
        {
            Begin(SourceTab, "Public GitHub  /  main",
                snapshot.BothWorkflowsPassed ? "Both workflow runs passed" : "Source checks on hold",
                "Only the public Companion repository was checked. This does not associate a build or authorize a release.",
                snapshot.BothWorkflowsPassed ? "Brand" : "Amber");
            Row("Read at", snapshot.ReadUtc.ToLocalTime().ToString("g"));
            Row("Main revision", snapshot.Revision);
            if (evidence is { } local)
                Row("Selected pair", snapshot.Revision == local.SourceRevision
                    ? "Same source revision reported. Review package evidence."
                    : "The selected package has a different source revision.", "Amber");
            Actions(fetch, load);
            foreach (var (name, run) in new[] { ("Source checks", snapshot.Source), ("Extended checks", snapshot.Extended) })
            {
                Group(name + (run.RunId == null ? "" : $"   ·   Run {run.RunId}"));
                var length = run.ElapsedSeconds is int seconds ? $"   ·   {seconds / 60}m {seconds % 60:00}s" : "";
                Row("Workflow", (run.Passed ? "Passed" : "Held") + length, run.Passed ? "Brand" : "Amber");
                Row("Run revision", run.Revision ?? "No run found");
                foreach (var hold in run.Holds) Row("Check required", hold, "Alert");
                foreach (var job in run.Jobs)
                    Row(job.Status, job.Name, job.Status != "success" ? "Alert" : run.Passed ? "Brand" : "Quiet");
            }
            return;
        }
        if (report == null)
        {
            Begin(SourceTab, "Source checks", "Check the public Companion revision",
                "Read the latest source and extended runs on main. The app contacts GitHub only when you choose to read or refresh the checks.");
            if (sourceError != null) Notice("GitHub status unavailable", sourceError, "Alert");
            Notice("Public source only", "No package, local path, private revision or operator identity is sent. Open an example report for an offline demonstration.");
            Actions(fetch, load);
            return;
        }
        var pass = report.SourceStatus == "pass";
        Begin(SourceTab, "Synthetic example  /  " + report.Scope,
            pass ? "Source checks passed" : "Source checks on hold",
            "This report is for a fictional handoff. Its results cannot qualify the selected signed trial.", pass ? "Brand" : "Amber");
        Row("Branch", report.Branch);
        Row("Issue and PR", (report.Issue?.ToString() ?? "No issue") + "   /   " + (report.Pr?.ToString() ?? "No PR"));
        Row("Reviewed commit", report.ReviewedSha ?? "Unavailable");
        Row("Tested commit", report.TestedSha ?? "Unavailable");
        Row("Merged commit", report.MergedSha ?? "Not merged");
        Row("Service route", report.ServiceRoute);
        foreach (var (name, checks) in new[] { ("Source", report.Checks.Source), ("Extended", report.Checks.Extended) })
        {
            int good = checks.Jobs.Count(x => x.Value == "pass");
            var matches = report.IsCurrent(checks);
            var stale = matches ? "" : "   ·   Revision mismatch";
            Row(name + " checks", $"{good} of {checks.Jobs.Count} passed" + stale,
                matches && good == checks.Jobs.Count ? "Brand" : "Amber");
            Row(name + " revision", checks.Sha ?? "Missing", matches ? "Ink" : "Alert");
            foreach (var item in checks.Jobs.Where(x => x.Value != "pass"))
                Row(item.Key, item.Value, "Alert");
        }
        if (report.Open.Length > 0) Notice("Open source checks", string.Join(Environment.NewLine, report.Open), "Amber");
        if (report.WindowsOpen.Length > 0)
            Notice("Windows work still required", string.Join(Environment.NewLine, report.WindowsOpen), "Amber");
        Actions(fetch, load);
        Group("Changes and recovery");
        Row("What changed", string.Join("  ", report.UserVisibleChanges.DefaultIfEmpty("No desktop change")));
        Row("Compatibility", report.Compatibility ?? "Source only");
        Row("Contracts", report.Contracts);
        Row("Deferred", string.Join("  ", report.Deferred.DefaultIfEmpty("None reported")));
        Row("Data changes", report.Migrations);
        Row("Recovery", report.Recovery);
        Row("Skipped", string.Join("  ", report.Skips.DefaultIfEmpty("None reported")));
    }
}
