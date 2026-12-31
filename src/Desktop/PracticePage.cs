using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Companion.Releases;

namespace Companion.Desktop;

public partial class MainWindow
{
    private Scenario scenario;
    private static readonly Dictionary<Scenario, (string Name, string Effect)> Options = new()
    {
        [Scenario.Desktop] = ("Routine desktop fix", "Leave the service in place and verify the desktop delivery."),
        [Scenario.Service] = ("Service upgrade", "Replace a practice service package and verify delivery to a workstation fixture."),
        [Scenario.Backup] = ("Backup cannot be verified", "Stop before the first change if the recovery point is unproven."),
        [Scenario.Login] = ("Older desktop cannot sign in", "Keep the new save while restoring the prior practice service."),
        [Scenario.Setup] = ("Shared installer fails", "The feed is visible before the shared setup is synchronized."),
        [Scenario.Workstation] = ("Missing first workstation receipt", "A release is incomplete when the workstation cannot be confirmed."),
        [Scenario.Disconnect] = ("Connection lost after service change", "Reopen the original job and verify its effects before continuing.")
    };

    private void PracticeClicked(object sender, RoutedEventArgs e) => ShowPractice();
    private void ShowHistory(object sender, RoutedEventArgs e) => History();

    public void ShowPractice()
    {
        Begin(PracticeTab, "Rehearsal  /  fictional packages", "Try a release with practice data",
            "Choose an outcome. Each rehearsal uses a new folder, temporary test certificates and inert files. It never uses the selected real trial.");
        Group("Scenario");
        var choice = new ComboBox
        {
            ItemsSource = Options.Select(x => x.Value.Name), SelectedIndex = (int)scenario,
            Padding = new Thickness(10, 8, 10, 8), MinHeight = 39
        };
        AutomationProperties.SetName(choice, "Rehearsal scenario");
        Add(choice, 8);
        var explanation = Text(Options[scenario].Effect, 13.5, "Quiet");
        Add(explanation, 9);
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedIndex < 0) return;
            scenario = (Scenario)choice.SelectedIndex;
            explanation.Text = Options[scenario].Effect;
        };
        Group("What you can verify here");
        Row("Files", "Signed fixture records and complete package contents");
        Row("Recovery", "Backup readback, service state and later saves");
        Row("Delivery", "Feed, shared setup and workstation copies");
        Notice("Windows qualification remains separate", "A practice success cannot verify a real Windows account, service, backup or installer.");
        Actions(ActionButton("Review rehearsal", Decision, true));
    }

    private void Decision()
    {
        Begin(PracticeTab, "Simulated decision  /  no production access", "Review the practice pair", Options[scenario].Effect);
        Group(Options[scenario].Name);
        Row("Desktop", "1.0.0   to   1.0.1");
        Row("Service", scenario == Scenario.Desktop ? "Keep the current package" : "Change the practice package");
        Row("Destination", "Isolated local exercise");
        Row("Decision window", "Two hours including recovery and observation");
        Row("Recovery owner", "Practice operator");
        Notice("This decision is for one exercise", "No installed application files, Windows settings or production records will change. A rehearsal receipt stays on this computer.", "Amber");
        Actions(ActionButton("Run rehearsal", async () => await RunPracticeAsync(scenario), true),
            ActionButton("Back to scenarios", ShowPractice));
    }

    public Task RunPracticeAsync(Scenario selected) => DoAsync("Running isolated release checks...", async () =>
    {
        var result = await Task.Run(() => exercises.Start(selected));
        Result(result);
    });

    private void Result(ExerciseResult result)
    {
        var r = result.Receipt;
        var (title, tone, summary) = r.Status switch
        {
            "Verified" => ("Practice release verified", "Brand", "The service package, feed, shared setup and first workstation fixture match. Windows acceptance is still open."),
            "Partial" => ("Delivery is incomplete", "Alert", "The feed may be visible. Identify recipients and verify the shared setup before any further distribution."),
            "Recovered" => ("Previous service recovered", "Amber", "The practice service is back at baseline. The later save was retained and the new release remains on hold."),
            "Held" => ("Release held", "Amber", "The exercise stopped before publication. Inspect the last verified step before another attempt."),
            "NeedsReview" => ("Operator review required", "Alert", "A safe recovery could not be established. Keep the backup, current files and journal."),
            _ => ("Interrupted operation", "Amber", "The last receipt may precede a completed write. Reconcile this operation to read the actual state without creating another job.")
        };
        Begin(PracticeTab, "Rehearsal receipt  /  " + r.Status, title, summary, tone);
        Row("Practice ID", r.OperationId.ToString("D"));
        Row("Recorded", r.UpdatedUtc.ToLocalTime().ToString("g"));
        Row("Production", "No authorization", "Amber");
        var next = new List<Button>();
        if (!r.Terminal)
            next.Add(ActionButton("Reconcile this exercise", async () =>
                await DoAsync("Checking the original operation...", async () =>
                {
                    var reconciled = await Task.Run(() => exercises.Reconcile(result.Directory));
                    Result(reconciled);
                }), true));
        next.Add(ActionButton("Another rehearsal", ShowPractice, r.Terminal));
        next.Add(ActionButton("Receipts", History));
        Actions([.. next]);
        Group("Recorded steps");
        foreach (var line in r.Events)
        {
            var fields = line.Split(" | ", 3);
            if (fields.Length == 3) Row(fields[1], fields[2]);
        }
    }

    private void History()
    {
        Begin(HistoryTab, "Practice only", "Rehearsal receipts", "Open the original operation to inspect the last confirmed step. Incomplete steps remain visible.");
        try
        {
            var warnings = new List<string>();
            var receipts = exercises.History(warnings.Add).OrderByDescending(x => x.Receipt.UpdatedUtc).ToList();
            if (warnings.Count > 0)
                Notice("Some receipts could not be read", string.Join(Environment.NewLine, warnings), "Alert");
            if (receipts.Count == 0 && warnings.Count == 0)
            {
                Notice("No rehearsals yet", "Start with a desktop correction or try a service failure and recovery.");
                Actions(ActionButton("Try a rehearsal", ShowPractice, true));
                return;
            }
            Group($"{receipts.Count} local exercises");
            foreach (var item in receipts)
            {
                var r = item.Receipt;
                var link = ActionButton($"{r.UpdatedUtc.ToLocalTime():g}     /     {r.Status}     /     {r.OperationId.ToString("N")[..8]}",
                    () => Result(item));
                link.HorizontalContentAlignment = HorizontalAlignment.Left;
                Add(link, 7);
            }
        }
        catch (Exception ex) { Notice("Unable to read a practice receipt", ex.Message, "Alert"); }
    }
}
