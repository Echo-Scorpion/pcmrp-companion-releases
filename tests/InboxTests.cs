using Companion.Protocol;
using Companion.Releases;

public sealed class InboxTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("inbox-tests-").FullName;

    private (WatchProfile, string) Fixture()
    {
        var data = Practice.Create(Path.Combine(root, "demo"), true);
        var source = Path.Combine(data, "inbox");
        var trust = Wire.Read<Trust>(File.ReadAllBytes(Path.Combine(data, "trust.json")));
        var pair = Selection.Check(source, trust, Approval.Practice, DateTimeOffset.UtcNow);
        return (new(source, Path.Combine(source, "baseline.json"), trust.PublisherSha256,
            [pair.After.BackendManifestSha256]), Path.Combine(root, "cache"));
    }

    [Fact]
    public void PollStagesACompleteVerifiedPairAndReopensItsPin()
    {
        var (profile, cache) = Fixture();
        var box = new TrialInbox(profile, cache);
        var first = box.Refresh();
        Assert.Equal("1.0.1", first.Waiting?.Version);
        var chosen = box.SetPin(true, first);
        Assert.Equal(first.Waiting, chosen.Pinned);
        Assert.Null(chosen.Waiting);
        var reopened = new TrialInbox(profile, cache);
        Assert.Equal(chosen, reopened.Refresh());
        Assert.Equal(first, reopened.SetPin(false, chosen));
        Assert.Equal("1.0.1", reopened.InspectCurrent(first).Version);
    }

    [Fact]
    public void MissingPreapprovalOrWrongInstallerDoesNotAdvanceTheQueue()
    {
        var (profile, cache) = Fixture();
        var box = new TrialInbox(profile with { ReviewedManifests = [] }, cache);
        Assert.Throws<InvalidDataException>(() => box.Refresh());
        File.WriteAllText(Path.Combine(profile.Inbox, "installer.bin"), "damaged");
        var fresh = new TrialInbox(profile, cache);
        Assert.Throws<InvalidDataException>(() => fresh.Refresh());
        Assert.Equal(TrialQueue.Empty, fresh.Read());
    }

    [Fact]
    public void StaleDownloadedFileCannotBePinned()
    {
        var (profile, cache) = Fixture();
        var box = new TrialInbox(profile, cache);
        var waiting = box.Refresh().Waiting!;
        File.AppendAllText(Path.Combine(cache,waiting.RecordSha256,"desktop.bin"), "unexpected");
        Assert.Throws<InvalidDataException>(() => box.SetPin(true, new TrialQueue(null, waiting)));
        Assert.Null(box.Read().Pinned);
    }

    [Fact]
    public void OperatorFolderCannotBeClaimedAsOwnedCache()
    {
        var (profile, cache) = Fixture();
        var digest = Wire.Digest(File.ReadAllBytes(Path.Combine(profile.Inbox, "candidate.json")));
        var folder = Directory.CreateDirectory(Path.Combine(cache, digest)).FullName;
        foreach (var name in new[] { "desktop.bin", "installer.bin", "service.zip", "candidate.json" })
            File.Copy(Path.Combine(profile.Inbox, name), Path.Combine(folder, name));
        Assert.Throws<InvalidDataException>(() => new TrialInbox(profile, cache).Refresh());
        Assert.True(File.Exists(Path.Combine(folder, "desktop.bin")));
    }

    [Fact]
    public void CacheMustBeSeparateFromInputAndBaseline()
    {
        var (profile, cache) = Fixture();
        foreach (var path in new[] { root, profile.Inbox, Path.Combine(profile.Inbox, "cache") })
            Assert.Throws<InvalidDataException>(() => new TrialInbox(profile, path));
        var overlapping = profile with { Baseline = Path.Combine(cache, "baseline.json") };
        Assert.Throws<InvalidDataException>(() => new TrialInbox(overlapping, cache));
    }

    [Fact]
    public void MissingCacheBytesCannotPassEvenIfReleaseIsUnchanged()
    {
        var (profile, cache) = Fixture();
        var box = new TrialInbox(profile, cache);
        var queued = box.Refresh();
        File.Delete(Path.Combine(cache, queued.Waiting!.RecordSha256, "desktop.bin"));
        Assert.Throws<InvalidDataException>(() => box.Refresh());
        Assert.Equal(queued, box.Read());
    }

    [Fact]
    public void ASecondWindowCannotChangeTheDisplayedSelection()
    {
        var (profile, cache) = Fixture();
        var viewer = new TrialInbox(profile, cache);
        var other = new TrialInbox(profile, cache);
        var seen = viewer.Refresh();
        var pinned = other.SetPin(true, seen);
        Assert.Throws<InvalidDataException>(() => viewer.SetPin(true, seen));
        Assert.Throws<InvalidDataException>(() => viewer.InspectCurrent(seen));
        Assert.Throws<InvalidDataException>(() => viewer.SetPin(false, seen));
        Assert.Equal(pinned, viewer.Read());
    }

    [Fact]
    public void PartialIncomingFilesKeepThePriorPinAvailable()
    {
        var (profile, cache) = Fixture();
        var inbox = new TrialInbox(profile, cache);
        var pinned = inbox.SetPin(true, inbox.Refresh());
        File.Delete(Path.Combine(profile.Inbox, "installer.bin"));
        Assert.Throws<InboxPendingException>(() => inbox.Refresh());
        Assert.Equal(pinned.Pinned!.RecordSha256, inbox.InspectCurrent(pinned).CandidateRecordSha256);
    }

    [Fact]
    public void RetainedReviewInputsCanBeStagedWithoutRenamingThem()
    {
        var (profile, cache) = Fixture();
        var stable = Release.Read(Artifacts.Read(profile.Baseline), profile.PublisherSha256, "stable");
        var old = Path.Combine(root, "demo", "target", "service.zip");
        var input = new ArtifactPaths("local/setup.exe", "local/application.exe", "local/backend.zip");
        Directory.CreateDirectory(Path.Combine(root, "local"));
        File.Move(Path.Combine(profile.Inbox, "installer.bin"), Path.Combine(root, input.Installer));
        File.Move(Path.Combine(profile.Inbox, "desktop.bin"), Path.Combine(root, input.Executable));
        File.Move(Path.Combine(profile.Inbox, "service.zip"), Path.Combine(root, input.Backend));
        var path = Path.Combine(root, "watch.local.json");
        var record = new
        {
            profile.Inbox, profile.Baseline, profile.PublisherSha256, profile.ReviewedManifests,
            sourceFiles = input, previousService = new PreviousService(old, stable.BackendManifestSha256)
        };
        File.WriteAllBytes(path, Wire.Write(record));
        var ready = WatchProfile.Load(path);
        var inbox = new TrialInbox(ready, cache);
        var received = inbox.Refresh();
        Assert.Equal(1, inbox.InspectCurrent(received).Comparison!.Replaced);
        Assert.True(File.Exists(Path.Combine(root, input.Installer)));
        var overlapping = ready with { SourceFiles = input with { Installer = Path.Combine(cache, "input.exe") } };
        Assert.Throws<InvalidDataException>(() => new TrialInbox(overlapping, cache));
    }

    [Fact]
    public void FileTouchTriggersOnlyOneExpensiveRecheck()
    {
        var (profile, cache) = Fixture();
        var box = new TrialInbox(profile, cache);
        var entry = box.Refresh().Waiting!;
        var folder = Path.Combine(cache, entry.RecordSha256);
        var file = Path.Combine(folder, "service.zip");
        var marker = Directory.GetFiles(folder, ".releases-owned*").Single();
        var before = File.ReadAllBytes(marker);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-20));
        box.Scan();
        var after = File.ReadAllBytes(marker);
        Assert.False(after.SequenceEqual(before));
        box.Scan();
        Assert.Equal(after, File.ReadAllBytes(marker));
    }

    public void Dispose() => Directory.Delete(root, true);
}
