using Companion.Releases;
using System.Text.Json;

public sealed class GitHubTests
{
    private const string Root = "https://api.github.com/repos/Echo-Scorpion/pcmrp-companion/";
    private static readonly string Head = new('a', 40);
    private static readonly string Other = new('b', 40);

    private sealed class Fixture(string scenario) : HttpMessageHandler
    {
        private int reads;
        private int sourceRequests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Null(message.Content);
            Assert.Null(message.Headers.Authorization);
            var address = message.RequestUri!.AbsoluteUri;
            Assert.StartsWith(Root, address);
            var path = address[Root.Length..];
            object response = path switch
            {
                "git/ref/heads/main" => new { @ref = "refs/heads/main", @object = new
                    { type = "commit", sha = ++reads == 2 && scenario == "moved" ? Other : Head } },
                "actions/workflows/checks.yml/runs?branch=main&event=push&per_page=1" => Runs(false),
                "actions/workflows/extended.yml/runs?branch=main&event=workflow_dispatch&per_page=1" => Runs(true),
                "actions/runs/1/attempts/1/jobs?per_page=100" => Jobs(false),
                "actions/runs/2/attempts/1/jobs?per_page=100" => Jobs(true),
                _ => throw new InvalidOperationException("Unexpected URL " + address)
            };
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(response))
            });
        }

        private object Runs(bool extended)
        {
            if (extended && scenario == "absent") return new { total_count = 0, workflow_runs = Array.Empty<object>() };
            var repo = new { full_name = "Echo-Scorpion/pcmrp-companion" };
            var run = new
            {
                id = extended ? 2 : 1,
                run_attempt = !extended && ++sourceRequests > 1 && scenario == "rerun" ? 2 : 1,
                head_branch = "main", repository = repo, head_repository = repo,
                head_sha = extended && scenario == "stale" ? Other : Head,
                @event = extended ? "workflow_dispatch" : "push",
                path = ".github/workflows/" + (extended ? "extended.yml" : "checks.yml"),
                status = "completed", conclusion = "success",
                created_at = "2025-01-01T10:00:00Z", updated_at = "2025-01-01T10:03:52Z"
            };
            return new { total_count = 2, workflow_runs = new[] { run } };
        }

        private object Jobs(bool extended)
        {
            string[] names = extended
                ? ["Full frontend unit suite", "Windows script parsing and offline checks"]
                : ["Generated clients and native request rules", "Assembly example and source boundaries",
                   "Planning engine on Python 3.13", "Markdown, links and API reference", "Planning interface and frontend build"];
            if (!extended && scenario == "split") names = [.. names, "Planning tests and desktop history", "Frontend lint"];
            if (extended && scenario == "missing") names = names[..1];
            if (extended && scenario == "renamed") names[0] = "Unexpected";
            var jobs = names.Select((name, index) => new
            {
                name, run_id = extended ? 2 : 1, run_attempt = scenario == "attempt" ? 2 : 1,
                head_sha = scenario == "stale" && extended || scenario == "jobMismatch" ? Other : Head,
                status = "completed", conclusion = index == 0 && scenario == "skip" ? "skipped" : "success"
            }).ToArray();
            return new { total_count = jobs.Length + (scenario == "truncated" ? 1 : 0), jobs };
        }
    }

    [Theory]
    [InlineData("normal", true)]
    [InlineData("split", true)]
    [InlineData("skip", false)]
    [InlineData("stale", false)]
    [InlineData("absent", false)]
    [InlineData("missing", false)]
    [InlineData("renamed", false)]
    public async Task PublicRunsMustCoverTheSelectedCommit(string scenario, bool expected)
    {
        using var http = new HttpClient(new Fixture(scenario));
        var snapshot = await GitHubChecks.ReadAsync(http, CancellationToken.None);
        Assert.Equal(Head, snapshot.Revision);
        Assert.Equal(232, snapshot.Source.ElapsedSeconds);
        Assert.Equal(expected, snapshot.BothWorkflowsPassed);
        Assert.False(snapshot.DeploymentAuthorized);
    }

    [Theory]
    [InlineData("rerun")]
    [InlineData("moved")]
    [InlineData("attempt")]
    [InlineData("jobMismatch")]
    [InlineData("truncated")]
    public async Task DoNotCombineInconsistentReads(string scenario)
    {
        using var http = new HttpClient(new Fixture(scenario));
        await Assert.ThrowsAsync<InvalidDataException>(() => GitHubChecks.ReadAsync(http, CancellationToken.None));
    }
}
