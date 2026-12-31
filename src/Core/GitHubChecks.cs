using System.Net.Http.Headers;
using System.Text.Json;
using Companion.Protocol;

namespace Companion.Releases;

public sealed record HostedJob(string Name, string Status);
public sealed record HostedWorkflow(long? RunId, string? Revision, int? ElapsedSeconds,
    HostedJob[] Jobs, string[] Holds)
{
    public bool Passed => RunId != null && Holds.Length == 0;
}
public sealed record SourceSnapshot(string Revision, DateTimeOffset ReadUtc,
    HostedWorkflow Source, HostedWorkflow Extended)
{
    public bool BothWorkflowsPassed => Source.Passed && Extended.Passed;
    public bool DeploymentAuthorized => false;
}

// Explicit read of public CI only. No local file, revision, URL or identity is an input to a request.
public static class GitHubChecks
{
    private const string Project = "Echo-Scorpion/pcmrp-companion";
    private const string Base = "https://api.github.com/repos/" + Project + "/";
    private static readonly string[] Standard = ["Assembly example and source boundaries",
        "Markdown, links and API reference", "Generated clients and native request rules",
        "Planning interface and frontend build", "Planning engine on Python 3.13"];
    private static readonly string[] Split = [.. Standard, "Planning tests and desktop history", "Frontend lint"];
    private static readonly string[] Extra = ["Full frontend unit suite", "Windows script parsing and offline checks"];

    public static async Task<SourceSnapshot> FetchAsync(CancellationToken stop = default)
    {
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
        };
        using var http = new HttpClient(handler) { MaxResponseContentBufferSize = 2 << 20 };
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop);
        cancel.CancelAfter(TimeSpan.FromSeconds(35));
        return await ReadAsync(http, cancel.Token);
    }

    internal static async Task<SourceSnapshot> ReadAsync(HttpClient client, CancellationToken token)
    {
        async Task<JsonElement> Fetch(string path)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Base + path);
            request.Headers.UserAgent.ParseAdd("CompanionReleases/0.1");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2026-03-10");
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            using var response = await client.SendAsync(request, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new InvalidDataException($"Public GitHub check unavailable (HTTP {(int)response.StatusCode}). Retry later.");
            var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
            return doc.RootElement.Clone();
        }

        async Task<string> Head()
        {
            var root = await Fetch("git/ref/heads/main").ConfigureAwait(false);
            var item = root.GetProperty("object");
            var revision = Field(item, "sha");
            Wire.Require(Field(root, "ref") == "refs/heads/main" && Field(item, "type") == "commit"
                && Wire.Revision(revision), "Unexpected GitHub branch.");
            return revision;
        }

        var observed = new List<(string Path, string Identity)>();
        static string Identity(JsonElement result)
        {
            var runs = result.GetProperty("workflow_runs");
            if (runs.GetArrayLength() == 0) return "no runs";
            var first = runs[0];
            return string.Join("/", first.GetProperty("id").GetInt64(), first.GetProperty("run_attempt").GetInt32(),
                Field(first, "head_sha"), Field(first, "status"), Outcome(first));
        }

        async Task<HostedWorkflow> Workflow(bool extended, string selected)
        {
            var file = extended ? "extended.yml" : "checks.yml";
            var trigger = extended ? "workflow_dispatch" : "push";
            var path = $"actions/workflows/{file}/runs?branch=main&event={trigger}&per_page=1";
            var listing = await Fetch(path).ConfigureAwait(false);
            observed.Add((path, Identity(listing)));
            var runs = listing.GetProperty("workflow_runs");
            if (runs.GetArrayLength() == 0) return new(null, null, null, [], ["No matching run on main."]);
            var run = runs[0];
            var id = run.GetProperty("id").GetInt64();
            var attempt = run.GetProperty("run_attempt").GetInt32();
            var revision = Field(run, "head_sha");
            Wire.Require(id > 0 && attempt > 0 && Wire.Revision(revision)
                && Field(run, "path") == ".github/workflows/" + file && Field(run, "event") == trigger
                && Field(run, "head_branch") == "main" && Field(run.GetProperty("repository"), "full_name") == Project
                && Field(run.GetProperty("head_repository"), "full_name") == Project,
                "Unexpected GitHub workflow identity.");
            var holds = new List<string>();
            if (revision != selected) holds.Add("This run covers a different commit. Retest the current main revision.");
            var result = Outcome(run);
            if (result != "success") holds.Add("Workflow is " + result + ".");
            var age = run.GetProperty("updated_at").GetDateTimeOffset() - run.GetProperty("created_at").GetDateTimeOffset();
            Wire.Require(age >= TimeSpan.Zero && age.TotalSeconds <= int.MaxValue, "Invalid run times.");
            int? elapsed = Field(run, "status") == "completed" ? (int)Math.Ceiling(age.TotalSeconds) : null;

            var page = await Fetch(FormattableString.Invariant($"actions/runs/{id}/attempts/{attempt}/jobs?per_page=100"))
                .ConfigureAwait(false);
            var rows = page.GetProperty("jobs");
            Wire.Require(page.GetProperty("total_count").GetInt32() == rows.GetArrayLength(), "Incomplete GitHub job list.");
            var jobs = new List<HostedJob>();
            foreach (var item in rows.EnumerateArray())
            {
                Wire.Require(item.GetProperty("run_id").GetInt64() == id
                    && item.GetProperty("run_attempt").GetInt32() == attempt && Field(item, "head_sha") == revision,
                    "A GitHub job belongs to a different attempt or revision.");
                var name = Field(item, "name");
                var status = Outcome(item);
                jobs.Add(new(name, status));
                if (status != "success") holds.Add(name + " is " + status + ".");
            }
            var expected = extended ? Extra : jobs.Any(x => x.Name is "Frontend lint" or "Planning tests and desktop history")
                ? Split : Standard;
            foreach (var label in expected)
                if (jobs.Count(x => x.Name == label) != 1) holds.Add("Missing or repeated job: " + label + ".");
            if (jobs.Any(job => !expected.Contains(job.Name))) holds.Add("Unexpected jobs. Review the workflow definition.");
            return new(id, revision, elapsed, [.. jobs], [.. holds]);
        }

        var commit = await Head().ConfigureAwait(false);
        var source = await Workflow(false, commit).ConfigureAwait(false);
        var extra = await Workflow(true, commit).ConfigureAwait(false);
        foreach (var entry in observed)
            Wire.Require(entry.Identity == Identity(await Fetch(entry.Path).ConfigureAwait(false)),
                "A GitHub run changed during review. Read the current attempt again.");
        Wire.Require(commit == await Head().ConfigureAwait(false), "The main revision changed. Read GitHub again.");
        return new(commit, DateTimeOffset.UtcNow, source, extra);
    }

    private static string Field(JsonElement input, string name)
    {
        var value = input.GetProperty(name).GetString();
        Wire.Require(!string.IsNullOrWhiteSpace(value) && value.Length <= 180 && !value.Any(char.IsControl),
            "Unexpected GitHub field.");
        return value!;
    }

    private static string Outcome(JsonElement row)
    {
        var state = Field(row, "status");
        if (state == "completed") return Field(row, "conclusion");
        return state == "success" ? "incomplete" : state;
    }
}
