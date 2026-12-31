using Companion.Protocol;
using Companion.Releases;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

public sealed class HandoffTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("approval-desk-").FullName;
    private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly X509Certificate2 cert;
    private readonly string profile, plan, index, proofs, delivery;
    private readonly EvidenceIndex proof;
    private readonly HandoffPlan input;

    public HandoffTests()
    {
        var now = DateTimeOffset.UtcNow;
        var parent = Practice.Create(Path.Combine(root, "source"), true);
        var old = Path.Combine(parent, "target");
        string Inbox(string file) => Path.Combine(parent, "inbox", file);
        var trust = Wire.Read<Trust>(Artifacts.Read(Path.Combine(parent, "trust.json")));
        var pair = Selection.Check(Path.Combine(parent, "inbox"), trust, Approval.Practice, DateTimeOffset.UtcNow);
        cert = new CertificateRequest("CN=Fictional reviewer", key, HashAlgorithmName.SHA256)
            .CreateSelfSigned(now.AddMinutes(-1), now.AddHours(2));
        var p = new ReviewInput(Inbox("candidate.json"), Inbox("baseline.json"),
            new(Inbox("installer.bin"), Inbox("desktop.bin"), Inbox("service.zip")),
            trust.PublisherSha256, pair.After.BackendManifestSha256,
            new(Path.Combine(old, "service.zip"), pair.Before.BackendManifestSha256));
        profile = Path.Combine(root, "review.json");
        File.WriteAllBytes(profile, Wire.Write(p));
        proofs = Directory.CreateDirectory(Path.Combine(root, "proof")).FullName;
        var rows = Qualification.Pending().Select(f => {
            var file = Path.Combine(root, f.Id + ".txt");
            File.WriteAllText(file, "Synthetic result for " + f.Id);
            return new Observation(f.Id, "recorded", "Fictional observation", file, Wire.Digest(Artifacts.Read(file)));
        }).ToArray();
        string revision = new('b', 40);
        index = Path.Combine(root, "observations.json");
        proof = new(EvidenceIndex.SchemaName, pair.Approval.BaselineSha256, pair.Approval.CandidateSha256,
            revision, revision, revision, DateTimeOffset.UtcNow, rows);
        File.WriteAllBytes(index, Wire.Write(proof));
        var hashes = new Dictionary<string, string>();
        foreach (var id in Evidence.Required)
        {
            var bytes = Encoding.UTF8.GetBytes("Fictional proof for " + id);
            File.WriteAllBytes(Path.Combine(proofs, id + ".bin"), bytes);
            hashes[id] = Wire.Digest(bytes);
        }
        var setup = Path.Combine(root, "setup.bin");
        File.WriteAllText(setup, "Isolated site-specific setup");
        plan = Path.Combine(root, "plan.json");
        input = new(profile, index, proofs, hashes, Inbox("stable.json"), setup,
            Wire.Digest(Artifacts.Read(setup)), Wire.Digest(cert.RawData), "2.25.123456789",
            "fictional-channel", "synthetic-operator", "reviewed", now.AddMinutes(60),
            10, 10, 15, new string('D', 64), new string('E', 64));
        File.WriteAllBytes(plan, Wire.Write(input));
        delivery = Path.Combine(root, "handoff");
    }

    private sealed class ReadingClock(DateTimeOffset start, DateTimeOffset finish) : TimeProvider
    {
        private int calls;
        public override DateTimeOffset GetUtcNow() => ++calls == 1 ? start : finish;
    }

    [Theory]
    [InlineData(-56, false)]
    [InlineData(-36, true)]
    [InlineData(-35, false)]
    [InlineData(-1, false)]
    public void ReviewRechecksWindowAfterReadingArtifacts(int endOffset, bool permitted)
    {
        var clock = new ReadingClock(input.WindowEndUtc.AddMinutes(-55), input.WindowEndUtc.AddMinutes(endOffset));
        var review = Handoff.Review(plan, clock);
        Assert.Equal(permitted, review.DecisionSha256 != null);
        Assert.Equal(permitted, review.Holds.Length == 0);
        Assert.False(review.OrderIssued);
    }

    [Fact]
    public void SigningHoldsAllReviewedInputsUntilRelease()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = ReviewInput.Load(profile);
        string[] files = [plan, profile, index, proof.Observations[0].File, p.PreviousService!.Archive,
            p.Artifacts.Backend, input.Stable, input.Setup, Path.Combine(proofs, "oldNativeSignIn.bin")];
        using (var held = new ApprovalInputs())
        {
            held.Lock(plan);
            Assert.Empty(Handoff.Review(plan).Holds);
            foreach (var path in files)
                Assert.Throws<IOException>(() => File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose());
        }
        foreach (var path in files) File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose();
    }

    [Fact]
    public void PlanThenExplicitSignatureProducesAReceiverCompatibleSelection()
    {
        var review = Handoff.Review(plan);
        Assert.Empty(review.Holds);
        Assert.False(review.SafeToDisconnect);
        Assert.False(File.Exists(Path.Combine(delivery, "approval.p7m")));
        var result = Handoff.Seal(plan, review.DecisionSha256!, delivery, cert);
        var p = ReviewInput.Load(profile);
        var checkedOrder = Selection.Check(delivery, new Trust(p.PublisherSha256, input.OperatorSha256,
            input.Destination), Approval.Connected, DateTimeOffset.UtcNow);
        Assert.Equal(checkedOrder.Approval.OperationId, result.OperationId);
        Assert.Equal(17, checkedOrder.Evidence.Receipts.Count);
        Assert.False(result.SafeToDisconnect);
        Assert.ThrowsAny<IOException>(() => Handoff.Seal(plan, review.DecisionSha256!, delivery, cert));
    }

    [Fact]
    public void SameTargetAndProcedureCannotPassReview()
    {
        File.WriteAllBytes(plan, Wire.Write(input with { ProcedureSha256 = input.TargetSha256 }));
        var report = Handoff.Review(plan);
        Assert.Null(report.DecisionSha256);
        Assert.Contains(report.Holds, text => text.Contains("procedure"));
    }

    [Fact]
    public void PrepareFilesWithoutAuthorizationAndDeliverOnlyNewDecisionRecords()
    {
        var cache = Path.Combine(root, "payloads");
        var result = Prestage.Prepare(plan, cache);
        Assert.Equal(7, Directory.GetFiles(cache).Length);
        Assert.False(result.SafeToDisconnect);
        Assert.False(result.DeploymentAuthorized);
        Assert.False(File.Exists(Path.Combine(cache, "approval.p7m")));
        Assert.ThrowsAny<IOException>(() => Prestage.Prepare(plan, cache));
        var review = Handoff.Review(plan);
        var signed = Handoff.Seal(plan, review.DecisionSha256!, delivery, cert);
        foreach (var path in Directory.GetFiles(cache))
            Assert.Equal(Wire.Digest(File.ReadAllBytes(path)),
                Wire.Digest(File.ReadAllBytes(Path.Combine(delivery, Path.GetFileName(path)))));
        Directory.CreateDirectory(Path.Combine(cache, "receipts"));
        foreach (var key in Evidence.Required)
        {
            var relative = Path.Combine("receipts", key + ".bin");
            File.Copy(Path.Combine(delivery, relative), Path.Combine(cache, relative));
        }
        foreach (string name in new[] { "evidence.json", "distribution.p7m", "approval.p7m" })
            File.Copy(Path.Combine(delivery, name), Path.Combine(cache, name));
        var p = ReviewInput.Load(profile);
        var order = Selection.Check(cache, new Trust(p.PublisherSha256, input.OperatorSha256, input.Destination),
            Approval.Connected, DateTimeOffset.UtcNow);
        Assert.Equal(signed.OperationId, order.Approval.OperationId);
    }

    [Fact]
    public void ChangedSetupCannotBeCached()
    {
        File.AppendAllText(input.Setup, "changed");
        var cache = Path.Combine(root, "payloads");
        Assert.Throws<InvalidDataException>(() => Prestage.Prepare(plan, cache));
        Assert.False(Directory.Exists(cache));
    }

    [Fact]
    public void NoFreshStartAtOrAfterTheLastSafeInstant()
    {
        var review = Handoff.Review(plan);
        var result = Handoff.Seal(plan, review.DecisionSha256!, delivery, cert);
        var signed = Artifacts.Read(Path.Combine(delivery, "approval.p7m"));
        var decision = Wire.Read<Approval>(Wire.VerifiedCms(signed, input.OperatorSha256));
        var seal = Wire.Read<DeliverySeal>(Wire.VerifiedCms(Artifacts.Read(
            Path.Combine(delivery, "distribution.p7m")), input.OperatorSha256));
        Assert.Equal(result.OperationId, seal.OperationId);
        Assert.Equal(result.LatestStartUtc, seal.LastStart(decision));
        seal.RequireCanStart(decision, signed, result.LatestStartUtc.AddTicks(-1));
        Assert.Throws<InvalidDataException>(() => seal.RequireCanStart(decision, signed, result.LatestStartUtc));
        Assert.Throws<InvalidDataException>(() => seal.RequireCanStart(decision, signed, result.LatestStartUtc.AddMinutes(1)));
        Assert.Throws<InvalidDataException>(() => seal.RequireCanStart(decision, [1, 2, 3], decision.ApprovedUtc));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("partial")]
    [InlineData("merge")]
    [InlineData("drift")]
    [InlineData("expired")]
    [InlineData("route")]
    [InlineData("time")]
    [InlineData("review")]
    [InlineData("setup")]
    [InlineData("wrongOperator")]
    public void ChangedOrIncompleteEvidenceCannotProduceAnOrder(string fault)
    {
        var prior = Handoff.Review(plan);
        Assert.Empty(prior.Holds);
        var next = input;
        switch (fault)
        {
            case "missing": File.Delete(Path.Combine(proofs, "oldNativeSignIn.bin")); break;
            case "partial":
                proof.Observations[0] = proof.Observations[0] with { State = "partial" };
                File.WriteAllBytes(index, Wire.Write(proof)); break;
            case "merge": File.WriteAllBytes(index, Wire.Write(proof with { MergedRevision = null })); break;
            case "drift": File.AppendAllText(Path.Combine(proofs, "laterWrites.bin"), "new"); break;
            case "expired": next = input with { WindowEndUtc = DateTimeOffset.UtcNow.AddMinutes(-1) }; break;
            case "route": next = input with { UpgradeRoute = "standard" }; break;
            case "time": next = input with { ExpectedMinutes = 55 }; break;
            case "review": next = input with { RecoveryOwner = "different" }; break;
            case "setup": File.AppendAllText(input.Setup, "changed"); break;
            case "wrongOperator": next = input with { OperatorSha256 = new string('C', 64) }; break;
        }
        File.WriteAllBytes(plan, Wire.Write(next));
        Assert.Throws<InvalidDataException>(() => Handoff.Seal(plan, prior.DecisionSha256!, delivery, cert));
        Assert.False(Directory.Exists(delivery));
    }

    public void Dispose()
    {
        cert.Dispose();
        key.Dispose();
        Directory.Delete(root, recursive: true);
    }
}
