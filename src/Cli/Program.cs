using System.Text.Json;
using Companion.Protocol;
using Companion.Releases;

const string help = """
    Companion Releases - local review only
      inspect PROFILE                 verify a trusted local review profile
      source REPORT                   read a fictional Cloud readiness report
      refresh WATCH_PROFILE CACHE     stage the latest eligible local candidate
      pin WATCH_PROFILE CACHE DIGEST   pin the selected waiting record
      unpin WATCH_PROFILE CACHE DIGEST release the selected pin
      queue WATCH_PROFILE CACHE       show the local queue
      prepare NEW_FOLDER              prepare an isolated service upgrade exercise
      prepare NEW_FOLDER unchanged    prepare a desktop-only exercise
      practice PARENT SCENARIO        run an isolated exercise and retain a receipt
    Scenarios: Desktop, Service, Login, Backup, Setup, Workstation, Disconnect
    This tool cannot install or authorize a production release.
    """;

try
{
    object output;
    int code = 0;
    switch (args)
    {
        case [] or ["-h"] or ["--help"]:
            Console.WriteLine(help);
            return 0;
        case ["inspect", var profile]:
            output = ReviewInput.Load(profile).Inspect();
            break;
        case ["source", var file]:
            var report = SourceReport.Parse(Artifacts.Read(file));
            output = new
            {
                report.Scope, report.SourceStatus, report.Synthetic, report.MergedSha, report.ServiceRoute,
                report.Open, report.WindowsOpen, report.InstallerVerified, report.ProductionAuthorized
            };
            if (report.SourceStatus == "hold") code = 3;
            break;
        case ["prepare", var folder]:
            output = new { PracticeFolder = Practice.Create(folder, true) };
            break;
        case ["prepare", var path, "unchanged"]:
            output = new { PracticeFolder = Practice.Create(path, false) };
            break;
        case ["practice", var parent, var name] when Enum.GetNames<Scenario>().Contains(name):
            var exercise = new Exercises(parent).Start(Enum.Parse<Scenario>(name));
            output = exercise;
            if (exercise.Receipt.Status != "Verified") code = 3;
            break;
        case [var operation, var watch, var cache] when operation is "refresh" or "queue":
            var inbox = new TrialInbox(WatchProfile.Load(watch), cache);
            output = operation == "refresh" ? inbox.Refresh() : inbox.Read();
            break;
        case [var change, var selectedWatch, var selectedCache, var digest] when change is "pin" or "unpin":
            var box = new TrialInbox(WatchProfile.Load(selectedWatch), selectedCache);
            var expected = box.Read();
            Wire.Require((change == "pin" ? expected.Waiting : expected.Pinned)?.RecordSha256 == digest,
                "Digest differs from the current selection. Review the queue again.");
            output = box.SetPin(change == "pin", expected);
            break;
        default:
            Console.Error.WriteLine(help);
            return 2;
    }
    Console.WriteLine(JsonSerializer.Serialize(output));
    return code;
}
catch (Exception e)
{
    Console.Error.WriteLine("Held: " + e.Message);
    return 1;
}
