using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Companion.Protocol;
using Companion.Releases;

namespace Companion.Desktop;

public partial class MainWindow
{
    private bool scanned;

    private void ShowInbox(object sender, RoutedEventArgs e) => Inbox();

    private TrialInbox Box()
    {
        var input = activeWatch ?? throw new InvalidOperationException("Select a watch profile.");
        var bytes = Artifacts.Read(input);
        Wire.Require(watchDigest == Wire.Digest(bytes), "Watch profile changed. Review it and reopen the file.");
        var folder = Wire.Digest(Encoding.UTF8.GetBytes(Path.GetFullPath(input)));
        return new TrialInbox(WatchProfile.Parse(input, bytes), Path.Combine(data, "Cache", folder));
    }

    private void ForgetStagedReview(string? reason)
    {
        if (!stagedReview) return;
        stagedReview = false;
        ResetEvidence();
        inspection = null;
        lastProfile = null;
        packageError = reason;
        if (page == ReviewTab) Review();
        else if (page == QualificationTab) QualificationPage();
    }

    public Task SelectWatchAsync(string profile) => DoAsync("Opening the selected local profile...", async () =>
    {
        poll.Stop();
        ForgetStagedReview(null);
        activeWatch = profile;
        watchDigest = null;
        queue = TrialQueue.Empty;
        checkedAt = null;
        ShowMonitoringError(null);
        Inbox();
        watchDigest = await Task.Run(() => Wire.Digest(Artifacts.Read(profile)));
        queue = await Task.Run(() => Box().Read());
        await CheckTransfer();
    }, WatchFailed);

    private void ShowMonitoringError(string? message)
    {
        inboxError = message;
        retry = false;
        MonitorBanner.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
        MonitorBanner.Text = message == null ? "" : "Inbox paused";
        MonitorBanner.ToolTip = message;
        InboxTab.ToolTip = message;
    }

    private void WatchFailed(string error)
    {
        poll.Stop();
        ShowMonitoringError(error);
        ForgetStagedReview(error);
        if (page == InboxTab) Inbox();
    }

    private async Task CheckTransfer(bool scanOnly = false)
    {
        var current = activeWatch;
        var identity = watchDigest;
        try
        {
            var received = await Task.Run(() => scanOnly ? Box().Scan(shutdown.Token) : Box().Refresh(shutdown.Token));
            if (shutdown.IsCancellationRequested || current != activeWatch || identity != watchDigest) return;
            if ((received.Pinned ?? received.Waiting) != (queue.Pinned ?? queue.Waiting))
                ForgetStagedReview("Selection changed. Review the new staged pair.");
            queue = received;
            ShowMonitoringError(null);
            scanned = scanOnly;
            checkedAt = DateTimeOffset.Now;
        }
        catch (InboxPendingException pending)
        {
            ShowMonitoringError(pending.Message);
            retry = true;
            MonitorBanner.Text = poll.IsEnabled ? "Transfer pending" : "Inbox waiting";
        }
        if (page == InboxTab) Inbox();
    }

    private Task RefreshAsync(bool scanOnly = false) =>
        DoAsync(scanOnly ? "Scanning local inbox..." : "Verifying the local files...",
            () => CheckTransfer(scanOnly), WatchFailed);

    private Task PinAsync() => DoAsync("Verifying the selected trial...", async () =>
    {
        var seen = queue;
        queue = await Task.Run(() => Box().SetPin(seen.Pinned == null, seen));
        if ((queue.Pinned ?? queue.Waiting) != (seen.Pinned ?? seen.Waiting))
            ForgetStagedReview("The selected trial changed.");
        Inbox();
    }, WatchFailed);

    private void Inbox()
    {
        var browse = ActionButton("Open watch profile", async () =>
        {
            var file = Pick("Choose a trusted local watch profile");
            if (file != null) await SelectWatchAsync(file);
        }, activeWatch == null);
        Begin(InboxTab, poll.IsEnabled ? "Monitoring  /  local folder" : "Trial inbox  /  manual check",
            "Stage the newest signed trial",
            "Pin the version under review. A newer eligible release can replace a waiting download without disturbing that pin.");
        Group("Local queue");
        Row("Pinned for review", queue.Pinned?.Version ?? "No pin");
        Row("Waiting", queue.Waiting?.Version ?? "Nothing waiting");
        Row(scanned ? "Inbox scanned" : "Files verified", checkedAt?.ToString("g") ?? "No completed check");
        Row("Installation", "Download only. Setup will not run here.", "Blue");
        if (inboxError != null)
            Notice(retry ? "Transfer pending" : "Monitoring paused", inboxError, retry ? "Amber" : "Alert");
        if (activeWatch == null)
        {
            Notice("Choose a private watch profile",
                "Select an approved inbox, signed baseline, publisher fingerprint and independently reviewed service manifests. Nothing is checked until you choose a profile.");
            var local = Path.Combine(AppContext.BaseDirectory, "watch.local.json");
            if (File.Exists(local))
            {
                Notice("Saved local profile", "Staging copies the complete signed pair to a private cache. Large installers can require a gigabyte or more. It will not start setup.");
                Actions(ActionButton("Stage saved pair", async () => await SelectWatchAsync(local), true), browse);
            }
            else Actions(browse);
            return;
        }
        if (inboxError == null || retry)
        {
            Notice("How the inbox works",
                "Automatic scans check the signed record and file metadata. Check now verifies all staged bytes. The queue keeps one pin and one waiting release. Monitoring stops when this app closes.");
            var auto = new CheckBox { Content = "Check every two minutes while the app is open", IsChecked = poll.IsEnabled };
            auto.Click += (_, _) =>
            {
                if (auto.IsChecked == true) poll.Start();
                else poll.Stop();
                if (retry) MonitorBanner.Text = poll.IsEnabled ? "Transfer pending" : "Inbox waiting";
                Inbox();
            };
            Add(auto, 18);
        }
        var buttons = new List<Button> { ActionButton("Check now", async () => await RefreshAsync(), true), browse };
        if ((inboxError == null || retry) && (queue.Waiting != null || queue.Pinned != null))
        {
            buttons.Add(ActionButton(queue.Pinned == null ? "Pin waiting trial" : "Unpin trial", async () => await PinAsync()));
            buttons.Add(ActionButton("Review staged pair", async () =>
                await DoAsync("Checking the staged pair...", async () =>
                {
                    var seen = queue;
                    var result = await Task.Run(() => Box().InspectCurrent(seen));
                    stagedReview = true;
                    ResetEvidence();
                    var proof = Path.Combine(AppContext.BaseDirectory, "evidence.local.json");
                    var saved = Path.Combine(AppContext.BaseDirectory, "watch.local.json");
                    if (activeWatch == saved && File.Exists(proof)) await ReadEvidence(result, proof);
                    inspection = result;
                    packageError = null;
                    lastProfile = null;
                    Review();
                }, error =>
                {
                    stagedReview = true;
                    WatchFailed(error);
                    Review();
                })));
        }
        Actions([.. buttons]);
    }
}
