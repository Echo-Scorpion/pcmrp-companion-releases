using System.Windows;
using Companion.Protocol;
using Companion.Releases;

namespace Companion.Desktop;

public partial class MainWindow
{
    private SourceReport? report;

    private void ShowSource(object sender, RoutedEventArgs e) => SourcePage();

    public Task ReadReportAsync(string path) => DoAsync("Checking source evidence...", async () =>
    {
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
        var load = ActionButton("Open source report", async () =>
        {
            var path = Pick("Select a source readiness report");
            if (path != null) await ReadReportAsync(path);
        }, true);
        if (report == null)
        {
            Begin(SourceTab, "Source checks", "Review a Cloud handoff",
                "Open a synthetic source readiness report to compare the tested and merged revisions, required jobs and remaining Windows checks.");
            Notice("Source evidence only", "No source report can verify a Windows installation or approve production.");
            Actions(load);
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
        Actions(load);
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
