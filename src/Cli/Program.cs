using System.Text.Json;
using Companion.Protocol;
using Companion.Releases;

const string help = """
    Companion Releases - local review and operator handoff
      inspect PROFILE                 verify a trusted local review profile
      evidence PROFILE INDEX          match local evidence to the signed pair
      prepare-cache PLAN NEW          stage seven inert files in a private Windows folder
      review-handoff PLAN             verify the full release and list any open requirements
      sign-handoff PLAN SHA256 NEW    sign the reviewed selection into a new private folder on Windows
      github                          read only the public Companion checks on main
      source REPORT                   read a fictional Cloud readiness report
      scan WATCH_PROFILE CACHE        use lightweight checks for unchanged staged files
      refresh WATCH_PROFILE CACHE     stage the latest eligible local candidate
      pin WATCH_PROFILE CACHE DIGEST   pin the selected waiting record
      unpin WATCH_PROFILE CACHE DIGEST release the selected pin
      staged WATCH_PROFILE CACHE      verify selected cache and compare a prior archive
      queue WATCH_PROFILE CACHE       show the local queue
      prepare NEW_FOLDER              prepare an isolated service upgrade exercise
      prepare NEW_FOLDER unchanged    prepare a desktop-only exercise
      practice PARENT SCENARIO        run an isolated exercise and retain a receipt
    Scenarios: Desktop, Service, Login, Backup, Setup, Workstation, Disconnect
    Only sign-handoff can issue a signed order. No command uploads, installs or starts a deployment.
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
            output = ReviewInput.InspectProfile(profile);
            break;
        case ["evidence", var review, var index]:
            output = Qualification.Read(ReviewInput.InspectProfile(review), index);
            code = 3; // Local evidence review never releases a production hold.
            break;
        case ["prepare-cache", var cachePlan, var newCache]:
            if (!OperatingSystem.IsWindows()) throw new InvalidDataException("Prepare private files on Windows.");
            output = Prestage.PrepareWindows(cachePlan, newCache);
            break;
        case ["review-handoff", var spec]:
            var handoff = Handoff.Review(spec);
            output = handoff;
            if (handoff.Holds.Length != 0) code = 3;
            break;
        case ["sign-handoff", var plan, var expectedDigest, var destination]:
            if (!OperatingSystem.IsWindows() || Console.IsInputRedirected || Console.IsOutputRedirected)
                throw new InvalidDataException("Use an interactive Windows operator console.");
            output = Handoff.SignReviewed(plan, expectedDigest, destination);
            break;
        case ["github"]:
            var snapshot = await GitHubChecks.FetchAsync();
            output = snapshot;
            if (!snapshot.BothWorkflowsPassed) code = 3;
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
        case [var operation, var watch, var cache] when operation is "refresh" or "queue" or "scan" or "staged":
            var inbox = new TrialInbox(WatchProfile.Load(watch), cache);
            output = operation switch
            {
                "scan" => inbox.Scan(),
                "refresh" => inbox.Refresh(),
                "staged" => inbox.InspectCurrent(inbox.Read()),
                _ => inbox.Read()
            };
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
