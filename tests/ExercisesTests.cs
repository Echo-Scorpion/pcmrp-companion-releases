using Companion.Releases;

public sealed class ExercisesTests : IDisposable
{
    private readonly string home = Directory.CreateTempSubdirectory("new-trial-").FullName;

    [Fact]
    public void ReopenAfterLossAndReconcileTheSameJob()
    {
        var result = new Exercises(home).Start(Scenario.Disconnect);
        Assert.Equal("Applying", result.Receipt.Status);
        var reopened = new Exercises(home);
        var saved = Assert.Single(reopened.History());
        var final = reopened.Reconcile(saved.Directory);
        Assert.Equal("Verified", final.Receipt.Status);
        Assert.Equal(result.Receipt.OperationId, final.Receipt.OperationId);
        Assert.Single(reopened.History());
    }

    [Theory]
    [InlineData(Scenario.Service, "Verified")]
    [InlineData(Scenario.Desktop, "Verified")]
    [InlineData(Scenario.Backup, "Held")]
    [InlineData(Scenario.Login, "Recovered")]
    [InlineData(Scenario.Setup, "Partial")]
    [InlineData(Scenario.Workstation, "Partial")]
    public void ShowWhatActuallyHappened(Scenario scenario, string expected)
    {
        var result = new Exercises(home).Start(scenario);
        Assert.Equal(expected, result.Receipt.Status);
        Assert.False(result.Receipt.ProductionAuthorized);
        Assert.False(result.Receipt.SafeToDisconnect);
    }

    [Fact]
    public void CorruptedReceiptCannotHideAnInterruptedJob()
    {
        var list = new Exercises(home);
        var first = list.Start(Scenario.Disconnect);
        var other = list.Start(Scenario.Desktop);
        File.WriteAllText(Path.Combine(other.Directory, "receipt.json"), "{}");
        Assert.Equal(first.Directory, Assert.Single(list.History()).Directory);
    }

    public void Dispose() => Directory.Delete(home, true);
}
