using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using Companion.Protocol;
using Companion.Releases;

public sealed class IntakeSeriesTests : IDisposable
{
    private readonly string home = Directory.CreateTempSubdirectory("series-").FullName;
    private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly X509Certificate2 publisher;
    private readonly Release sample;
    private readonly string inbox;
    private readonly string cache;
    private readonly TrialInbox box;

    public IntakeSeriesTests()
    {
        var now = DateTimeOffset.UtcNow;
        publisher = new CertificateRequest("CN=Queue Fixture", key, HashAlgorithmName.SHA256)
            .CreateSelfSigned(now.AddMinutes(-2), now.AddHours(1));
        var folder = Practice.Create(Path.Combine(home, "demo"), true);
        inbox = Path.Combine(folder, "inbox");
        cache = Path.Combine(home, "cache");
        var trust = Wire.Read<Trust>(Artifacts.Read(Path.Combine(folder, "trust.json")));
        var pair = Selection.Check(inbox, trust, Approval.Practice, now.AddMinutes(1));
        sample = pair.After;
        Save("baseline.json", pair.Before);
        box = new TrialInbox(new WatchProfile(inbox, Path.Combine(inbox, "baseline.json"),
            Wire.Digest(publisher.RawData), [sample.BackendManifestSha256]), cache);
    }

    private void Save(string name, Release release)
    {
        var cms = new SignedCms(new ContentInfo(Wire.Write(release)));
        cms.ComputeSignature(new CmsSigner(publisher)
        {
            IncludeOption = X509IncludeOption.EndCertOnly,
            DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1")
        }, true);
        File.WriteAllBytes(Path.Combine(inbox, name), Wire.Write(new { signedRelease = cms.Encode() }));
    }

    private TrialQueue Send(int index)
    {
        Save("candidate.json", sample with { Version = "1.0." + index });
        return box.Refresh();
    }

    [Fact]
    public void TenSuccessiveSignedArrivalsKeepOnePinAndOneWaitingDirectory()
    {
        var chosen = box.SetPin(true, Send(1));
        for (int i = 2; i <= 11; ++i)
        {
            var received = Send(i);
            Assert.Equal(chosen.Pinned, received.Pinned);
            Assert.Equal("1.0." + i, received.Waiting!.Version);
            Assert.Equal(2, Directory.EnumerateDirectories(cache).Count());
        }
        var queue = box.Read();
        Assert.Equal(chosen.Pinned!.RecordSha256, box.InspectCurrent(queue).CandidateRecordSha256);
        var next = box.SetPin(false, queue);
        Assert.Equal("1.0.11", box.InspectCurrent(next).Version);
        Assert.Single(Directory.EnumerateDirectories(cache));
    }

    [Fact]
    public void UnpinCannotRetireTheGoodSelectionInFavorOfABrokenOne()
    {
        var chosen = box.SetPin(true, Send(1));
        var next = Send(2);
        File.Delete(Path.Combine(cache, next.Waiting!.RecordSha256, "installer.bin"));
        Assert.Throws<InvalidDataException>(() => box.SetPin(false, next));
        Assert.Equal(next, box.Read());
        Assert.Equal(chosen.Pinned!.RecordSha256, box.InspectCurrent(next).CandidateRecordSha256);
    }

    [Fact]
    public void ArrivingUpdateCannotHideAChangedPin()
    {
        var chosen = box.SetPin(true, Send(1));
        File.AppendAllText(Path.Combine(cache, chosen.Pinned!.RecordSha256, "desktop.bin"), "drift");
        Assert.Throws<InvalidDataException>(() => Send(2));
        Assert.Equal(chosen, box.Read());
    }

    [Fact]
    public void RetirementPreservesUnrecognizedFiles()
    {
        var first = Send(1).Waiting!;
        var note = Path.Combine(cache, first.RecordSha256, "operator.txt");
        File.WriteAllText(note, "Do not remove");
        Send(2);
        Assert.Equal("Do not remove", File.ReadAllText(note));
        Assert.True(File.Exists(Path.Combine(cache, first.RecordSha256, "candidate.json")));
    }

    [Fact]
    public void QuietScanRechecksAChangedFileAndAHoldPreservesTheQueue()
    {
        var staged = Send(1);
        Assert.Equal(staged, box.Scan());
        var file = Path.Combine(cache, staged.Waiting!.RecordSha256, "installer.bin");
        File.AppendAllText(file, "Changed");
        Assert.Throws<InvalidDataException>(() => box.Scan());
        Assert.Equal(staged, box.Read());
    }

    [Fact]
    public void IncomingTransferCanBeCancelledWithoutChangingTheQueue()
    {
        var staged = Send(1);
        Save("candidate.json", sample with { Version = "1.0.2" });
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => box.Scan(stop.Token));
        Assert.Equal(staged, box.Read());
        Assert.Single(Directory.GetDirectories(cache));
    }

    public void Dispose()
    {
        publisher.Dispose();
        key.Dispose();
        Directory.Delete(home, true);
    }
}
