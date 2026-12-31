using Companion.Protocol;
using Companion.Releases;

public sealed class QualificationTests : IDisposable
{
    private readonly string home = Directory.CreateTempSubdirectory("evidence-").FullName;
    private string Index => Path.Combine(home, "evidence.local.json");

    private (Inspection Pair, EvidenceIndex Index) Create()
    {
        var folder = Practice.Create(Path.Combine(home, "check"), true);
        var trust = Wire.Read<Trust>(Artifacts.Read(Path.Combine(folder, "trust.json")));
        var inbox = Path.Combine(folder, "inbox");
        string Pick(string name) => Path.Combine(inbox, name);
        var selection = Selection.Check(inbox, trust, Approval.Practice, DateTimeOffset.UtcNow);
        var pair = new ReviewInput(Pick("candidate.json"), Pick("baseline.json"),
            new ArtifactPaths(Pick("installer.bin"), Pick("desktop.bin"), Pick("service.zip")),
            trust.PublisherSha256, selection.After.BackendManifestSha256).Inspect();
        var file = Path.Combine(home, "signed-pair.txt");
        File.WriteAllText(file, "A fictional observation.");
        var entry = new Observation("files", "recorded", "Fixture", "signed-pair.txt", Wire.Digest(Artifacts.Read(file)));
        var index = new EvidenceIndex(EvidenceIndex.SchemaName, pair.StableRecordSha256, pair.CandidateRecordSha256,
            new string('c', 40), null, null, DateTimeOffset.UtcNow, [entry]);
        File.WriteAllBytes(Index, Wire.Write(index));
        return (pair, index);
    }

    [Fact]
    public void SeparatesPrivateEvidenceFromReleaseAuthority()
    {
        var (pair, _) = Create();
        var evidence = Qualification.Read(pair, Index);
        Assert.Equal(1, evidence.MatchedFiles);
        Assert.Equal("recorded", evidence.Rows.Single(x => x.Id == "files").State);
        Assert.Equal("open", evidence.Rows.Single(x => x.Id == "priorClient").State);
        Assert.False(evidence.TestedMerge);
        Assert.False(evidence.DeploymentAuthorized);
        Assert.False(evidence.SafeToDisconnect);
        Assert.Contains(evidence.Rows, row => row.Id == "mixedRecovery");
    }

    [Fact]
    public void EvidenceCannotMoveToAnAdjacentSelection()
    {
        var (pair, _) = Create();
        Assert.Throws<InvalidDataException>(() => Qualification.Read(pair with { CandidateRecordSha256 = new string('A', 64) }, Index));
        Assert.Throws<InvalidDataException>(() => Qualification.Read(pair with { StableRecordSha256 = new string('F', 64) }, Index));
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("unknown")]
    [InlineData("approval")]
    [InlineData("incomplete")]
    [InlineData("future")]
    public void InvalidClaimsCannotBeDisplayedAsChecks(string problem)
    {
        var (pair, data) = Create();
        var row = data.Observations[0];
        var bad = problem switch
        {
            "duplicate" => data with { Observations = [row, row] },
            "unknown" => data with { Observations = [row with { Id = "irrelevant" }] },
            "approval" => data with { Observations = [row with { State = "approved" }] },
            "incomplete" => data with { Observations = [row with { Sha256 = "" }] },
            _ => data with { CapturedUtc = DateTimeOffset.UtcNow.AddDays(1) }
        };
        File.WriteAllBytes(Index, Wire.Write(bad));
        Assert.Throws<InvalidDataException>(() => Qualification.Read(pair, Index));
    }

    [Fact]
    public void MissingOrChangedAttachmentsRemainVisible()
    {
        var (pair, _) = Create();
        var file = Path.Combine(home, "signed-pair.txt");
        File.WriteAllText(file, "A different observation.");
        var changed = Qualification.Read(pair, Index);
        Assert.Equal(0, changed.MatchedFiles);
        Assert.Equal("changed", changed.Rows.Single(x => x.Id == "files").State);
        File.Delete(file);
        Assert.Equal("unavailable", Qualification.Read(pair, Index).Rows.Single(x => x.Id == "files").State);
    }

    [Fact]
    public void AllObservationsTogetherStillCannotQualifyProduction()
    {
        var (pair, data) = Create();
        var rows = Qualification.Read(pair, Index).Rows;
        var complete = data with
        {
            TestedRevision = data.SourceRevision, MergedRevision = data.SourceRevision,
            Observations = rows.Select(row => data.Observations[0] with { Id = row.Id }).ToArray()
        };
        File.WriteAllBytes(Index, Wire.Write(complete));
        var snapshot = Qualification.Read(pair, Index);
        Assert.True(snapshot.TestedMerge);
        Assert.False(snapshot.DeploymentAuthorized);
        Assert.Equal("ReviewOnly", snapshot.Disposition);
        Assert.Equal(1, snapshot.MatchedFiles);
    }

    public void Dispose() => Directory.Delete(home, true);
}
