using System.Text.Json;
using System.Text.Json.Serialization;
using Companion.Protocol;

namespace Companion.Releases;

// This is the Cloud reporter's synthetic source contract, distinct from signed Windows records.
public sealed record DesktopInfo(string? Version, string? InstallerSha256, string? ExecutableSha256);
public sealed record ServiceInfo(string? Version, string? ArchiveSha256, string? ManifestSha256);
public sealed record CheckGroup(string? Sha, Dictionary<string, string> Jobs);
public sealed record Checks(CheckGroup Source, CheckGroup Extended);
public sealed record SourceReport(string Schema, bool Synthetic, string SourceStatus, string Scope,
    string Branch, string? ReviewedSha, string? TestedSha, string? MergedSha, int? Issue, int? Pr,
    string[] UserVisibleChanges, string[] Deferred, string[] Skips, Checks Checks, DesktopInfo? Desktop,
    ServiceInfo? Service, string ServiceRoute, string? Compatibility, string Contracts, string Migrations,
    string Recovery, string[] Open, string[] WindowsOpen, bool InstallerVerified, bool ProductionAuthorized)
{
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 16
    };
    private static readonly string[] Normal = ["examples", "documentation", "clients", "interface.tests",
        "interface.lint", "interface.walkthrough", "materials"];
    private static readonly string[] Extended = ["vitest", "windows"];

    public static SourceReport Parse(byte[] bytes)
    {
        try
        {
            Wire.Require(bytes.Length is > 0 and <= 262144, "Invalid source report size.");
            var source = JsonSerializer.Deserialize<SourceReport>(bytes, Format)
                ?? throw new InvalidDataException("Missing report.");
            source.Validate();
            return source;
        }
        catch (JsonException ex) { throw new InvalidDataException("Source report format is incomplete or invalid.", ex); }
    }

    private static bool Digest(string? s) => s is { Length: 64 } && s.All(char.IsAsciiHexDigitLower) && s.Any(c => c != '0');

    public bool IsCurrent(CheckGroup group) =>
        Wire.Revision(group.Sha) && group.Sha == TestedSha && group.Sha == MergedSha;

    private void Validate()
    {
        Wire.Require(Schema == "pcmrp-source-readiness-1" && Synthetic && !InstallerVerified && !ProductionAuthorized,
            "Only synthetic, source-only evidence is accepted. It cannot grant release authority.");
        Wire.Require(SourceStatus is "pass" or "hold" && Scope is "source-only" or "desktop-only" or "changed-service",
            "Unknown report status or scope.");
        Wire.Require(Issue is null or > 0 && Pr is null or > 0
            && !new[] { Branch, Contracts, Migrations, Recovery }.Any(string.IsNullOrWhiteSpace)
            && new[] { UserVisibleChanges, Deferred, Skips, Open, WindowsOpen }
                .All(entries => entries.Length <= 256 && !entries.Any(string.IsNullOrWhiteSpace)), "Incomplete change record.");
        Wire.Require(Scope == "source-only" ? Desktop == null && Service == null && Compatibility == null
            : WindowsOpen.Length > 0, "Missing affected Windows checks.");
        var pass = SourceStatus == "pass";
        Wire.Require(pass == (Open.Length == 0) && (pass || ServiceRoute == "blocked"),
            "Inconsistent blocker list or release route.");
        Check(Checks.Source, Normal);
        Check(Checks.Extended, Extended);
        if (!pass) return;

        Wire.Require(Wire.Revision(ReviewedSha) && Wire.Revision(MergedSha) && TestedSha == MergedSha,
            "The exact merged revision must be tested.");
        Wire.Require(Scope switch
        {
            "source-only" => ServiceRoute == "none",
            "desktop-only" => ServiceRoute == "retain",
            _ => ServiceRoute == "review-worker-replacement"
        }, "Service route does not match scope.");
        if (Scope != "source-only")
            Wire.Require(Desktop != null && Service != null && Wire.VersionString(Desktop.Version)
                && Wire.VersionString(Service.Version) && Digest(Desktop.InstallerSha256) && Digest(Desktop.ExecutableSha256)
                && Digest(Service.ArchiveSha256) && Digest(Service.ManifestSha256)
                && !string.IsNullOrWhiteSpace(Compatibility), "Signed package references and compatibility are required.");
    }

    private void Check(CheckGroup block, string[] expected)
    {
        Wire.Require(block.Jobs.Count == expected.Length && expected.All(block.Jobs.ContainsKey),
            "Missing or unexpected CI jobs.");
        Wire.Require(block.Jobs.Values.All(x => x is "pass" or "fail" or "skipped" or "pending" or "cancelled" or "unknown"),
            "Invalid check status.");
        if (SourceStatus == "pass")
            Wire.Require(IsCurrent(block) && block.Jobs.Values.All(x => x == "pass"),
                "All jobs must pass on the selected commit.");
    }
}
