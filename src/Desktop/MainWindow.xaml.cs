using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Companion.Protocol;
using Companion.Releases;
using Microsoft.Win32;

namespace Companion.Desktop;

public partial class MainWindow : Window
{
    private readonly string data;
    private readonly Exercises exercises;
    private readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromMinutes(2) };
    private readonly CancellationTokenSource shutdown = new();
    private bool busy;
    private bool picking;
    private bool retry;
    private bool stagedReview;
    private string? watchDigest;
    private Button? page;
    private Inspection? inspection;
    private string? lastProfile;
    private string? packageError;
    private string? activeWatch;
    private TrialQueue queue = TrialQueue.Empty;
    private string? inboxError;
    private DateTimeOffset? checkedAt;

    public MainWindow(string? dataPath = null)
    {
        InitializeComponent();
        data = dataPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CompanionReleasesPreview");
        exercises = new Exercises(Path.Combine(data, "Exercises"));
        Footer.Text = "Ready for local file review";
        poll.Tick += async (_, _) =>
        {
            if (CanPoll) await RefreshAsync();
        };
        Activated += async (_, _) =>
        {
            if (CanPoll && (checkedAt == null || DateTimeOffset.Now - checkedAt >= poll.Interval))
                await RefreshAsync();
        };
        Loaded += (_, _) => SystemEvents.PowerModeChanged += OnPowerChange;
        Closed += (_, _) =>
        {
            SystemEvents.PowerModeChanged -= OnPowerChange;
            poll.Stop();
            shutdown.Cancel();
        };
        Review();
    }

    private bool CanPoll => poll.IsEnabled && !busy && !picking && activeWatch != null && !shutdown.IsCancellationRequested;

    private void OnPowerChange(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Resume)
            Dispatcher.InvokeAsync(async () => { if (CanPoll) await RefreshAsync(); });
    }

    private Brush ColorOf(string key) => (Brush)FindResource(key);

    private TextBlock Text(string text, double size = 14, string color = "Ink", bool bold = false) =>
        new()
        {
            Text = text, FontSize = size, Foreground = ColorOf(color),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, LineHeight = Math.Ceiling(size * 1.43)
        };

    private void Add(FrameworkElement element, int top = 0)
    {
        element.Margin = new Thickness(0, top, 0, 0);
        ContentArea.Children.Add(element);
    }

    private void Begin(Button tab, string state, string title, string intro, string tone = "Brand")
    {
        if (page != null) page.Tag = null;
        page = tab;
        tab.Tag = "selected";
        Scroll.ScrollToTop();
        ContentArea.Children.Clear();
        Add(Text(state.ToUpperInvariant(), 11.5, tone, true));
        Add(Text(title, 24, "Ink", true), 6);
        Add(Text(intro, 14, "Quiet"), 4);
    }

    private void Group(string name) => Add(Text(name, 15, "Ink", true), 19);

    private void Row(string title, string value, string tone = "Ink")
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var a = Text(title, 13.5, "Quiet");
        a.Margin = new Thickness(0, 0, 10, 0);
        var b = Text(value, 13.5, tone, true);
        Grid.SetColumn(b, 1);
        grid.Children.Add(a);
        grid.Children.Add(b);
        Add(new Border { Child = grid, BorderBrush = ColorOf("Rule"), BorderThickness = new(0, 0, 0, 1) });
    }

    private void Notice(string heading, string body, string tone = "Blue")
    {
        var content = new StackPanel();
        content.Children.Add(Text(heading, 14, tone, true));
        var detail = Text(body, 13);
        detail.Margin = new Thickness(0, 4, 0, 0);
        content.Children.Add(detail);
        var bg = tone switch { "Amber" => "Warm", "Alert" => "Rose", "Brand" => "Tint", _ => "Sky" };
        Add(new Border { Child = content, Padding = new Thickness(15, 12, 15, 13),
            Background = ColorOf(bg), CornerRadius = new CornerRadius(7) }, 17);
    }

    private string? Pick(string purpose)
    {
        var dlg = new OpenFileDialog { Title = purpose, Filter = "JSON records|*.json", CheckFileExists = true };
        picking = true;
        try { return dlg.ShowDialog(this) == true ? dlg.FileName : null; }
        finally { picking = false; }
    }

    private Button ActionButton(string label, Action act, bool primary = false)
    {
        var b = new Button { Content = label, Margin = new Thickness(0, 0, 10, 7) };
        if (primary) b.Style = (Style)FindResource("Primary");
        AutomationProperties.SetName(b, label);
        b.Click += (_, _) => { if (!busy) act(); };
        return b;
    }

    private void Actions(params Button[] buttons)
    {
        var panel = new WrapPanel();
        foreach (var b in buttons) panel.Children.Add(b);
        Add(panel, 20);
    }

    private async Task DoAsync(string progress, Func<Task> task, Action<string>? failed = null)
    {
        if (busy || picking || shutdown.IsCancellationRequested) return;
        busy = true;
        Navigation.IsEnabled = ContentArea.IsEnabled = false;
        Activity.Visibility = Visibility.Visible;
        Footer.Text = progress;
        try
        {
            await task();
            Footer.Text = "Last local check   " + DateTime.Now.ToString("t");
        }
        catch (Exception ex)
        {
            if (failed != null) failed(ex.Message);
            else Notice("Operation held", ex.Message, "Alert");
            Footer.Text = "Held. Check the selected input and local receipt.";
        }
        finally
        {
            Activity.Visibility = Visibility.Collapsed;
            Navigation.IsEnabled = ContentArea.IsEnabled = true;
            busy = false;
        }
    }

    private void ShowReview(object sender, RoutedEventArgs e) => Review();

    public Task OpenReviewAsync(string path) => DoAsync("Checking signed records, desktop files and every service member...",
        async () =>
        {
            var result = await Task.Run(() => ReviewInput.Load(path).Inspect());
            stagedReview = false;
            lastProfile = path;
            inspection = result;
            packageError = null;
            Review();
        },
        reason => { stagedReview = false; inspection = null; lastProfile = null; packageError = reason; Review(); });

    private static string Short(string hash) => hash[..12] + "…" + hash[^12..];

    private void Review()
    {
        var browse = ActionButton("Open review profile", async () =>
        {
            var file = Pick("Choose a trusted offline review profile");
            if (file != null) await OpenReviewAsync(file);
        }, true);
        if (inspection == null)
        {
            Begin(ReviewTab, "Package review", "Check a release before testing",
                "Open a trusted local profile to compare the signed stable and trial records with the selected files.");
            if (packageError != null) Notice("Verification held", packageError, "Alert");
            Group("What gets checked");
            Row("Release records", "Publisher, channel and version progression");
            Row("Desktop", "Installer length, installer and application fingerprints");
            Row("Service", "Reviewed manifest and every file in the archive");
            Row("Approval", "Unavailable in this preview", "Amber");
            Notice("Try the full sequence locally", "Run a rehearsal with disposable data to see how approval, recovery and delivery work. Your installed application stays unchanged.");
            var buttons = new List<Button> { browse };
            var saved = Path.Combine(AppContext.BaseDirectory, "review.local.json");
            if (File.Exists(saved)) buttons.Add(ActionButton("Check saved pair", async () => await OpenReviewAsync(saved)));
            buttons.Add(ActionButton("Try a rehearsal", ShowPractice));
            Actions([.. buttons]);
            return;
        }
        var v = inspection;
        Begin(ReviewTab, "Signed files verified  /  Windows checks open",
            $"Trial {v.Version}   from   {v.StableVersion}",
            "The retained records match the files. The installed service and live feed have not been queried.");
        Group("Package identity");
        var size = v.Candidate.InstallerBytes < 100000
            ? $"{v.Candidate.InstallerBytes:N0} bytes" : $"{v.Candidate.InstallerBytes / 1_000_000.0:N1} MB";
        Row("Desktop installer", $"{size}   ·   Verified", "Brand");
        Row("Service archive", $"{v.BackendMembers:N0} {(v.BackendMembers == 1 ? "member" : "members")} verified   ·   " +
            (v.ServiceChanged ? "Changed service" : "Unchanged service"), v.ServiceChanged ? "Amber" : "Brand");
        Row("Candidate record", Short(v.CandidateRecordSha256));
        Row("Prior stable record", Short(v.StableRecordSha256));
        Notice("Production remains on hold", v.Next + " File verification cannot establish Windows acceptance.", "Amber");
        var details = new StackPanel();
        foreach (var (key, hash) in new[]
        {
            ("Candidate record", v.CandidateRecordSha256), ("Prior stable record", v.StableRecordSha256),
            ("Installer", v.Candidate.InstallerSha256), ("Desktop", v.Candidate.ExecutableSha256),
            ("Service", v.Candidate.BackendSha256), ("Manifest", v.Candidate.BackendManifestSha256)
        })
        {
            details.Children.Add(Text(key, 12, "Quiet", true));
            details.Children.Add(new TextBox { Text = hash, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"), FontSize = 13, Padding = new(7), Margin = new(0, 2, 0, 8) });
        }
        Add(new Expander { Header = "Show full file fingerprints", Content = details }, 16);
        var actions = new List<Button> { browse };
        if (lastProfile is string selected)
            actions.Add(ActionButton("Recheck files", async () => await OpenReviewAsync(selected)));
        actions.Add(ActionButton("Try a rehearsal", ShowPractice));
        Actions([.. actions]);
    }
}
