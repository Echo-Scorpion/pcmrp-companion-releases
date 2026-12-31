using System.Text.Json;
using System.Text.Json.Nodes;
using Companion.Releases;

public sealed class SourceTests
{
    [Fact]
    public void AStatusLabelAloneCannotPass()
    {
        Assert.Throws<InvalidDataException>(() => SourceReport.Parse("""{"source_status":"pass"}"""u8.ToArray()));
    }

    private static byte[] Example(string name = "source") =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "examples", name + ".json"));

    [Fact]
    public void FullPassRecordIsLimitedToTheReviewedSource()
    {
        var report = SourceReport.Parse(Example());
        Assert.Equal("pass", report.SourceStatus);
        Assert.False(report.InstallerVerified);
        Assert.False(report.ProductionAuthorized);
        Assert.Equal("none", report.ServiceRoute);
    }

    [Theory]
    [InlineData("production_authorized", true)]
    [InlineData("installer_verified", true)]
    [InlineData("synthetic", false)]
    public void SourceFilesCannotClaimWindowsAuthority(string field, bool value)
    {
        var node = JsonNode.Parse(Example())!;
        node[field] = value;
        Assert.Throws<InvalidDataException>(() => SourceReport.Parse(JsonSerializer.SerializeToUtf8Bytes(node)));
    }

    [Fact]
    public void StaleAndSkippedChecksAreHeldEvenWithGreenLabels()
    {
        var held = SourceReport.Parse(Example("hold"));
        Assert.False(held.IsCurrent(held.Checks.Source));
        Assert.True(held.IsCurrent(held.Checks.Extended));
        Assert.Equal("skipped", held.Checks.Extended.Jobs["windows"]);
        foreach (var item in new[] { "source", "extended" })
        {
            var copy = JsonNode.Parse(Example())!;
            copy["checks"]![item] = JsonNode.Parse(Example("hold"))!["checks"]![item]!.DeepClone();
            Assert.Throws<InvalidDataException>(() => SourceReport.Parse(JsonSerializer.SerializeToUtf8Bytes(copy)));
        }
    }

    [Theory]
    [InlineData("reviewed_sha")]
    [InlineData("tested_sha")]
    [InlineData("merged_sha")]
    public void EachRevisionIsRequired(string field)
    {
        var node = JsonNode.Parse(Example())!;
        node[field] = null;
        Assert.Throws<InvalidDataException>(() => SourceReport.Parse(JsonSerializer.SerializeToUtf8Bytes(node)));
    }
}
