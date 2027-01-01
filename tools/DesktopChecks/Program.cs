using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Companion.Desktop;
using Companion.Protocol;
using Companion.Releases;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var work = Directory.CreateTempSubdirectory("companion-ui-test-").FullName;
        int code = 1;
        app.Dispatcher.BeginInvoke(new Action(async () =>
        {
            try
            {
                await Check(work, args);
                code = 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); }
            finally { app.Dispatcher.InvokeShutdown(); }
        }));
        System.Windows.Threading.Dispatcher.Run();
        Directory.Delete(work, true);
        return code;
    }

    private static IEnumerable<T> Find<T>(DependencyObject obj) where T : DependencyObject
    {
        if (obj is T match) yield return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(obj); ++i)
            foreach (var child in Find<T>(VisualTreeHelper.GetChild(obj, i))) yield return child;
    }

    private static async Task Check(string work, string[] args)
    {
        int calls = 0;
        Task<SourceSnapshot> Fetch(CancellationToken _)
        {
            if (++calls > 1) throw new IOException("Fictional offline case");
            string revision = new('b', 40);
            return Task.FromResult(new SourceSnapshot(revision, DateTimeOffset.UtcNow,
                new HostedWorkflow(10, revision, 213, [new HostedJob("Sample", "success")], []),
                new HostedWorkflow(9, new string('a', 40), 400, [], ["Retest the current main revision."])));
        }
        var window = new MainWindow(work, Fetch);
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        void Layout(int width = 1014, int height = 701)
        {
            content.Measure(new Size(width, height));
            content.Arrange(new Rect(0, 0, width, height));
            content.UpdateLayout();
        }
        void Read(string phrase)
        {
            Layout();
            if (!Find<TextBlock>(content).Any(t => t.Text.Contains(phrase)))
                throw new InvalidOperationException("Missing text: " + phrase);
            if (!Find<TextBlock>(content).Any(t => t.Text == "Production disabled"))
                throw new InvalidOperationException("Missing production lock.");
        }
        void Click(string label)
        {
            Layout();
            var button = Find<Button>(content).First(b => (b.Content as string) == label || b.Name == label);
            if (!button.IsEnabled) throw new InvalidOperationException(label + " disabled.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Ready()
        {
            for (int i = 0; i < 600; i++)
            {
                if (((UIElement)window.FindName("ContentArea")).IsEnabled) return;
                await Task.Delay(50);
            }
            throw new TimeoutException("App did not go idle.");
        }
        void Render(string key, int width = 1014, int height = 701)
        {
            Layout(width, height);
            if (args.Length == 0) return;
            Directory.CreateDirectory(args[0]);
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            image.Render(content);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var output = File.Create(Path.Combine(args[0], key + ".png"));
            encoder.Save(output);
        }
        Read("Check a release");
        Render("home");
        Click("Try a rehearsal");
        Read("Choose an outcome");
        Render("practice");
        foreach (var scenario in Enum.GetValues<Scenario>())
        {
            Layout();
            Find<ComboBox>(content).Single().SelectedIndex = (int)scenario;
            Click("Review rehearsal");
            Read("Review the practice pair");
            if (scenario == Scenario.Service) Render("decision");
            Click("Run rehearsal");
            await Ready();
            Read(scenario switch
            {
                Scenario.Setup or Scenario.Workstation => "Delivery is incomplete",
                Scenario.Login => "Previous service recovered",
                Scenario.Backup => "Release held",
                Scenario.Disconnect => "Interrupted operation",
                _ => "Practice release verified"
            });
            if (scenario == Scenario.Disconnect)
            {
                Render("interrupted");
                Click("Reconcile this exercise");
                await Ready();
                Read("Practice release verified");
            }
            if (scenario == Scenario.Login) Render("recovered", 800, 570);
            Click("Another rehearsal");
        }
        Click("HistoryTab");
        Read("7 local exercises");
        Render("history");

        var seed = Practice.Create(Path.Combine(work, "seed"), true);
        var trust = Wire.Read<Trust>(File.ReadAllBytes(Path.Combine(seed, "trust.json")));
        var inbox = Path.Combine(seed, "inbox");
        var pick = Selection.Check(inbox, trust, Approval.Practice, DateTimeOffset.UtcNow);
        var watch = Path.Combine(work, "watch.local.json");
        File.WriteAllBytes(watch, Wire.Write(new WatchProfile(inbox, Path.Combine(inbox, "baseline.json"),
            trust.PublisherSha256, [pick.After.BackendManifestSha256])));
        await window.SelectWatchAsync(watch);
        Read("1.0.1");
        Click("Pin waiting trial");
        await Ready();
        Read("Unpin trial");
        Render("pinned");
        Click("Review staged pair");
        await Ready();
        Read("Trial 1.0.1");
        Render("verified");
        Click("View Windows checks");
        Read("Still open");
        Click("Package details");
        Click("InboxTab");
        var incomplete = Path.Combine(inbox, "installer.bin");
        File.Delete(incomplete);
        Click("Check now");
        await Ready();
        Read("Transfer pending");
        Click("Review staged pair");
        await Ready();
        Read("Trial 1.0.1");
        Read("Inbox waiting");
        Click("InboxTab");
        var cached = Directory.GetFiles(Path.Combine(work, "Cache"), "desktop.bin", SearchOption.AllDirectories).Single();
        File.WriteAllText(cached, "changed");
        Click("Review staged pair");
        await Ready();
        Read("Verification held");
        Read("Inbox paused");
        if (Find<TextBlock>(content).Any(t => t.Text.Contains("SIGNED FILES VERIFIED")))
            throw new InvalidDataException("Stale verification remained visible.");
        await window.OpenReviewAsync(watch);
        Read("Verification held");
        Click("SourceTab");
        if (calls != 0) throw new InvalidOperationException("Unexpected request.");
        Click("Read public GitHub checks");
        await Ready();
        Read("Retest the current main revision.");
        Read("3m 33s");
        Click("Refresh from GitHub");
        await Ready();
        Read("GitHub status unavailable");
        await window.ReadReportAsync(watch);
        Read("Report rejected");
        if (args.Length >= 2)
        {
            await window.ReadReportAsync(args[1]);
            Read("Source checks passed");
            Render("source");
        }
        if (args.Length >= 3)
        {
            await window.ReadReportAsync(args[2]);
            Read("Source checks on hold");
            Read("Revision mismatch");
            Read("skipped");
            Render("held");
        }
        var review = new ReviewInput(Path.Combine(inbox, "candidate.json"), Path.Combine(inbox, "baseline.json"),
            new ArtifactPaths(Path.Combine(inbox, "installer.bin"), Path.Combine(inbox, "desktop.bin"), Path.Combine(inbox, "service.zip")),
            trust.PublisherSha256, pick.After.BackendManifestSha256,
            new PreviousService(Path.Combine(seed, "target", "service.zip"), pick.Before.BackendManifestSha256));
        File.WriteAllText(Path.Combine(inbox, "installer.bin"), "inert setup B");
        var profile = Path.Combine(work, "review.local.json");
        var evidencePath = Path.Combine(work, "evidence.local.json");
        var note = Path.Combine(work, "observation.txt");
        var status = new EvidenceIndex(EvidenceIndex.SchemaName, pick.Approval.BaselineSha256,
            pick.Approval.CandidateSha256, new string('c', 40), null, null, DateTimeOffset.UtcNow,
            [new Observation("upgradeRoute", "blocked", "Dependency review required.", note, Wire.Digest("Observation"u8.ToArray()))]);
        File.WriteAllBytes(evidencePath, Wire.Write(status));
        File.WriteAllText(note, "Observation");
        File.WriteAllBytes(profile, Wire.Write(review));
        await window.OpenReviewAsync(profile, evidencePath);
        Read("1 supporting file");
        Read("Service procedure   ·   blocked");
        Click("View Windows checks");
        Read("Dependency review required.");
        File.AppendAllText(note, "Changed");
        Click("Package details");
        Click("Recheck files");
        await Ready();
        Click("View Windows checks");
        Read("The supporting file changed.");
        var staged = status with
        {
            Schema = EvidenceIndex.StagedSchema,
            Observations = [new Observation("priorCompatibility", "partial", "Saved work available",
                note, Wire.Digest(File.ReadAllBytes(note)))]
        };
        File.WriteAllBytes(evidencePath, Wire.Write(staged));
        await window.OpenReviewAsync(profile, evidencePath);
        Read("Both live sign-ins still pending");
        Click("View Windows checks");
        Read("0 of 8 recorded");
        Read("Existing desktop 1.0.0");
        Read("New desktop 1.0.1");
        Read("Saved work available");
        Read("Migration and recovery");
        Render("staged-review");
        if (args.Length == 5)
        {
            var local = new MainWindow(work);
            await local.OpenReviewAsync(args[3], args[4]);
            var localContent = (FrameworkElement)local.Content;
            local.Content = null;
            content = localContent;
            Read("supporting files matched");
            Read("Dependency locks");
            Render("private-review");
            Click("View Windows checks");
            Read("Blocked or changed");
            Render("private-checks");
            local.Close();
        }
        window.Close();
        Console.WriteLine("PASS: 7 rehearsals, restart reconciliation, history, pin, partial transfer, file review, source reports and invalid input.");
    }
}
