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
        var window = new MainWindow(work);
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
        window.Close();
        Console.WriteLine("PASS: 7 rehearsals, restart reconciliation, history, pin, partial transfer, file review, source reports and invalid input.");
    }
}
