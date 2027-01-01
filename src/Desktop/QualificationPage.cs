using System.Windows;
using Companion.Protocol;
using Companion.Releases;

namespace Companion.Desktop;

public partial class MainWindow
{
    private Qualification? evidence;
    private string? evidenceError;
    private string? evidencePath;

    private void ResetEvidence()
    {
        evidence = null;
        evidencePath = null;
        evidenceError = null;
    }

    private async Task ReadEvidence(Inspection selection, string index)
    {
        ResetEvidence();
        evidencePath = index;
        try { evidence = await Task.Run(() => Qualification.Read(selection, index)); }
        catch (Exception error) { evidenceError = error.Message; }
    }

    private void ShowQualification(object sender, RoutedEventArgs e) => QualificationPage();

    private void QualificationPage()
    {
        var pair = inspection;
        if (pair == null)
        {
            Begin(QualificationTab, "Windows checks", "Start with the signed pair",
                "A local evidence index belongs to an exact stable record and a specific candidate.");
            Actions(ActionButton("Review packages", Review, true));
            return;
        }
        var staged = evidence?.IsStaged == true;
        Begin(QualificationTab, "Offline review  /  production held",
            $"Windows checks for {pair.Version}",
            staged
                ? "Review the laptop results first. Both versions still need a live check before anyone receives the update."
                : "These are historical observations. Matching a supporting file proves its contents are unchanged since indexing. Each result still needs operator review.", "Amber");

        if (evidenceError != null) Notice("Evidence not loaded", evidenceError, "Alert");
        if (evidence is { } data)
        {
            if (staged)
                Row("Laptop rehearsal", $"{data.Rows.Count(r => r.State == "recorded")} of {data.Rows.Length} recorded   ·   Live checks pending", "Amber");
            Row("Snapshot", $"{data.CapturedUtc.ToLocalTime():g}   ·   {data.MatchedFiles} supporting files matched");
            Row("Source revision", data.SourceRevision);
            Row("Tested merge", data.TestedMerge ? "Same revision reported" : "No matching tested merge recorded", "Amber");
        }
        else if (evidenceError == null)
            Notice("No evidence loaded", "Open a trusted local index to compare prior results with this pair.");
        var open = ActionButton("Open evidence index", async () =>
        {
            var file = Pick("Choose an operator-reviewed evidence index");
            if (file == null) return;
            await DoAsync("Comparing the selected evidence...", async () =>
            {
                await ReadEvidence(pair, file);
                QualificationPage();
            });
        });
        Actions(ActionButton("Package details", Review, true), open);

        if (staged)
        {
            Group("After approval  /  before publishing");
            Row($"Existing desktop {pair.StableVersion}", "Pending   ·   Sign in after activation and reopen saved work through the gateway.", "Amber");
            Row($"New desktop {pair.Version}", "Pending   ·   Repeat with the new version before the feed or shared installer changes.", "Amber");
            Group("On this laptop  /  isolated data");
        }
        var rows = evidence?.Rows ?? Qualification.Pending().ToArray();
        var groups = new[]
        {
            ("Blocked or changed", new[] { "blocked", "changed", "unavailable" }, "Alert"),
            ("Still open", new[] { "open" }, "Amber"),
            ("Partial checks", new[] { "partial" }, "Amber"),
            ("Recorded observations", new[] { "recorded" }, "Blue")
        };
        foreach (var (name, states, tone) in groups)
        {
            var records = rows.Where(x => states.Contains(x.State)).ToList();
            if (records.Count == 0) continue;
            Group($"{name}   ·   {records.Count}");
            foreach (var row in records)
                Row(row.Title, (row.State is "changed" or "blocked" or "unavailable"
                    ? row.State.ToUpperInvariant() + "   ·   " : "") + row.Detail, tone);
        }
        Notice("When to disconnect", "Wait for confirmation from the server that it has taken over the approved job. Reviewing these files does not transfer a release.", "Amber");
    }
}
