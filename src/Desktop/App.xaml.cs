using System.Windows;

namespace Companion.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow();
        window.Show();
        if (e.Args is ["--review", var path]) _ = window.OpenReviewAsync(path);
        if (e.Args is ["--review", var profile, "--evidence", var ledger]) _ = window.OpenReviewAsync(profile, ledger);
        if (e.Args is ["--practice"]) window.ShowPractice();
    }
}
