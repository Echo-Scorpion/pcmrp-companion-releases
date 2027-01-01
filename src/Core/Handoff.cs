using Companion.Protocol;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Companion.Releases;

// Trusted local input, never accepted from the release inbox. Relative paths resolve
// against the plan. Receipt digests are pinned by the reviewing operator, not invented
// from whichever files happen to exist at signing time.
public sealed record HandoffPlan(string ReviewProfile, string Observations, string Receipts,
    Dictionary<string, string> ReceiptSha256, string Stable, string Setup, string SetupSha256,
    string OperatorSha256, string OperatorPurpose, string Destination, string RecoveryOwner,
    string UpgradeRoute, DateTimeOffset WindowEndUtc, int RecoveryMinutes, int ObservationMinutes,
    int ExpectedMinutes, string TargetSha256, string ProcedureSha256);

public sealed record HandoffReview(string FromVersion, string Version, string SourceRevision,
    string Destination, string RecoveryOwner, string UpgradeRoute, DateTimeOffset WindowEndUtc,
    int RecoveryMinutes, int ObservationMinutes, int ExpectedMinutes, string BaselineSha256, string CandidateSha256,
    string InstallerSha256, string ServiceSha256, string OldDesktopSha256, string NewDesktopSha256,
    string ReviewedManifestSha256, string StableSha256, string SetupSha256,
    string OperatorSha256, string TargetSha256, string ProcedureSha256, string[] Holds, string? DecisionSha256)
{
    public bool SafeToDisconnect => false;
    public bool OrderIssued => false;
    public string? BeforePublication => UpgradeRoute == Evidence.Staged ? Qualification.ClientGate : null;
    public DateTimeOffset? StartBeforeUtc => DecisionSha256 == null ? null :
        WindowEndUtc.AddMinutes(-RecoveryMinutes - ObservationMinutes - ExpectedMinutes);
}

public sealed record SealedHandoff(Guid OperationId, string CandidateSha256, string Destination,
    string ApprovalSha256, string DistributionSha256, DateTimeOffset LatestStartUtc, DateTimeOffset DeadlineUtc)
{
    public bool SafeToDisconnect => false;
    public bool Received => false;
}

public static class Handoff
{
    private sealed record PlanData(HandoffPlan Plan, ReviewInput Profile, HandoffReview Report, byte[] Evidence,
        string Directory, long SetupLength);

    private static string Local(string file, string root)
    {
        var path = Path.GetFullPath(file, root);
        Practice.RequireLocal(Path.GetDirectoryName(path) ?? throw new InvalidDataException("Local path required."));
        return path;
    }

    private static PlanData Inspect(string file, DateTimeOffset now, TimeProvider? clock = null)
    {
        var raw = Artifacts.Read(file);
        var p = Wire.Read<HandoffPlan>(raw);
        string Resolve(string value) => Local(value, Path.GetDirectoryName(Path.GetFullPath(file))!);
        var profilePath = Resolve(p.ReviewProfile);
        var localEvidence = Resolve(p.Observations);
        var proofFolder = Resolve(p.Receipts);
        var profileBytes = Artifacts.Read(profilePath);
        var profile = ReviewInput.Load(profilePath);
        var selection = profile.Inspect();
        var original = Artifacts.Read(localEvidence);
        var observations = Qualification.Read(selection, localEvidence, original, out var index);
        var before = Release.Read(Artifacts.Read(profile.Baseline), profile.PublisherSha256, "stable");
        var stable = Artifacts.Read(Resolve(p.Stable), 65536);
        selection.Candidate.RequirePromotion(Release.Read(stable, profile.PublisherSha256, "stable"));
        using var setup = Artifacts.Open(Resolve(p.Setup), DeliverySeal.SetupLimit);
        var setupHash = Wire.Digest(setup);
        var holds = new List<string>();
        if (!observations.TestedMerge) holds.Add("Tested and merged revision must match the frozen source.");
        if (observations.CapturedUtc > now) holds.Add("Evidence postdates the decision.");
        foreach (var row in observations.Rows.Where(r => r.State != "recorded"))
            holds.Add(row.Title + " (" + row.State + ")");
        if (!Wire.Hash(p.OperatorSha256) || p.OperatorSha256 == profile.PublisherSha256 ||
            !System.Text.RegularExpressions.Regex.IsMatch(p.OperatorPurpose, @"\A2\.25\.[1-9][0-9]{0,38}\z"))
            holds.Add("Enroll a dedicated operator and purpose.");
        if (p.Destination == Practice.Destination || !Label(p.Destination) || !Label(p.RecoveryOwner))
            holds.Add("Record the approved destination and recovery owner.");
        if (setupHash != p.SetupSha256) holds.Add("The approved workstation package changed.");
        if (!Wire.Hash(p.TargetSha256) || !Wire.Hash(p.ProcedureSha256) || p.TargetSha256 == p.ProcedureSha256)
            holds.Add("Pin distinct destination configuration and recovery procedure files.");
        // Matching counts or locks are not proof that the updater accepts a service replacement.
        if (selection.Comparison == null || !Evidence.DistributionRoute(p.UpgradeRoute, selection.ServiceChanged))
            holds.Add("Review the service replacement and recovery route against the retained archive.");
        var staged = p.UpgradeRoute == Evidence.Staged;
        if (observations.IsStaged != staged)
            holds.Add("The evidence index and delivery route must use the same qualification procedure.");
        if (staged && !Evidence.DistinctBuilds(before, selection.Candidate))
            holds.Add(Qualification.StagedIdentities);
        bool EnoughTime(DateTimeOffset at) => at >= now && p.WindowEndUtc.Offset == TimeSpan.Zero
            && p.WindowEndUtc > at && p.WindowEndUtc - at <= TimeSpan.FromHours(staged ? 24 : 1)
            && p.RecoveryMinutes is >= 1 and <= 720 && p.ObservationMinutes is >= 1 and <= 720
            && p.ExpectedMinutes is >= 1 and < 1440 && p.WindowEndUtc - at >
                TimeSpan.FromMinutes(p.RecoveryMinutes + p.ObservationMinutes + p.ExpectedMinutes);
        var windowValid = EnoughTime(now);
        if (!windowValid)
            holds.Add("Approve a current window with enough time for deployment, recovery and observation.");
        var after = selection.Candidate;
        var required = Evidence.RequiredFor(p.UpgradeRoute);
        foreach (var name in required)
        {
            if (!p.ReceiptSha256.TryGetValue(name, out var pin) || !Wire.Hash(pin))
            {
                holds.Add("Missing receipt: " + name);
                continue;
            }
            if (staged && !index.Observations.Any(item => item.Id == name && item.Sha256 == pin))
                holds.Add("The handoff file differs from the laptop observation for " + name + ".");
            try
            {
                using var stream = Artifacts.Open(Path.Combine(proofFolder, name + ".bin"), 16L << 20);
                if (Wire.Digest(stream) != pin) holds.Add("Changed receipt: " + name);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            { holds.Add("Unavailable receipt: " + name); }
        }
        if (p.ReceiptSha256.Keys.Except(required, StringComparer.Ordinal).Any())
            holds.Add("Unexpected receipt names.");
        if (p.ReceiptSha256.TryGetValue("oldNativeSignIn", out var old) &&
            p.ReceiptSha256.GetValueOrDefault("newNativeSignIn") == old) holds.Add("Separate old and new sign-in proof required.");
        var evidence = Wire.Write(new Evidence(Approval.Connected, observations.TestedRevision ?? "",
            observations.MergedRevision ?? "", selection.StableRecordSha256, selection.CandidateRecordSha256,
            before.ExecutableSha256, after.ExecutableSha256, after.BackendManifestSha256,
            p.UpgradeRoute, observations.CapturedUtc, p.ReceiptSha256));
        var stableHash = Wire.Digest(stable);
        var decision = Wire.Digest(Wire.Write(new { plan = Wire.Digest(raw), profile = Wire.Digest(profileBytes),
            qualifications = Wire.Digest(original), evidence = Wire.Digest(evidence), stableHash, setupHash }));
        Wire.Require(Artifacts.Read(file).SequenceEqual(raw) && Artifacts.Read(profilePath).SequenceEqual(profileBytes)
            && Artifacts.Read(localEvidence).SequenceEqual(original), "Inputs changed during review.");
        if (windowValid && !EnoughTime((clock ?? TimeProvider.System).GetUtcNow()))
            holds.Add("The clock or available window changed during review.");
        var report = new HandoffReview(selection.StableVersion, selection.Version, observations.SourceRevision,
            p.Destination, p.RecoveryOwner, p.UpgradeRoute, p.WindowEndUtc,
            p.RecoveryMinutes, p.ObservationMinutes, p.ExpectedMinutes,
            selection.StableRecordSha256, selection.CandidateRecordSha256, after.InstallerSha256,
            after.BackendSha256, before.ExecutableSha256, after.ExecutableSha256, after.BackendManifestSha256,
            stableHash, setupHash, p.OperatorSha256, p.TargetSha256, p.ProcedureSha256,
            [.. holds], holds.Count == 0 ? decision : null);
        return new(p with { Stable = Resolve(p.Stable), Setup = Resolve(p.Setup) }, profile, report, evidence,
            proofFolder, setup.Length);
    }

    private static bool Label(string value) => value.Length is > 0 and <= 80 && value == value.Trim()
        && !value.Any(char.IsControl);

    public static HandoffReview Review(string file) => Review(file, TimeProvider.System);

    internal static HandoffReview Review(string file, TimeProvider time) => Inspect(file, time.GetUtcNow(), time).Report;

    [SupportedOSPlatform("windows")]
    public static SealedHandoff SignReviewed(string plan, string expected, string output)
    {
        if (!OperatingSystem.IsWindows() || Console.IsInputRedirected || Console.IsOutputRedirected)
            throw new InvalidDataException("Use an interactive Windows operator console.");
        var final = Path.GetFullPath(output);
        PrivateWindowsRoot(Path.GetDirectoryName(final) ?? throw new InvalidDataException("Private parent required."));
        Wire.Require(!final.Any(char.IsControl), "Unexpected characters in directory name.");
        var data = Inspect(plan, DateTimeOffset.UtcNow);
        RequireDecision(data, expected);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(data.Report,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Private destination folder " + final);
        var confirmation = $"APPROVE {data.Report.Version} {expected[^12..]}";
        Console.WriteLine("This signs a production order for the displayed pair and destination.");
        Console.WriteLine($"The receiver must take custody before {data.Report.StartBeforeUtc:O}.");
        Console.WriteLine("Check the window, operator acceptance, recovery owner and stop conditions.");
        Console.WriteLine("To sign this order type " + confirmation);
        Wire.Require(Console.ReadLine() == confirmation, "Order cancelled.");
        var now = DateTimeOffset.UtcNow;
        using var held = new ApprovalInputs();
        held.Lock(plan);
        data = Inspect(plan, now);
        RequireDecision(data, expected);
        PrivateWindowsRoot(Path.GetDirectoryName(final)!);
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.OpenExistingOnly | OpenFlags.ReadOnly);
        using var cert = store.Certificates.Single(c =>
            c.GetCertHashString(HashAlgorithmName.SHA256) == data.Plan.OperatorSha256);
        using var key = cert.GetRSAPrivateKey();
        var eku = cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single();
        Wire.Require(key is RSACng rsa && rsa.KeySize >= 3072 && !rsa.Key.IsMachineKey
            && rsa.Key.ExportPolicy == CngExportPolicies.None && rsa.Key.KeyUsage == CngKeyUsages.Signing
            && cert.Extensions.OfType<X509KeyUsageExtension>().Single().KeyUsages == X509KeyUsageFlags.DigitalSignature
            && eku.Critical && eku.EnhancedKeyUsages.Cast<Oid>().Single().Value == data.Plan.OperatorPurpose,
            "Select the enrolled user signing certificate.");
        return SealVerified(data, expected, final, cert, now, requirePrivateRoot: true);
    }

    [SupportedOSPlatform("windows")]
    internal static void PrivateWindowsRoot(string path)
    {
        CheckFolder(path);
        using var user = WindowsIdentity.GetCurrent();
        var sid = user.User?.Value ?? throw new InvalidDataException("Windows operator required.");
        bool Trusted(string s) => s == sid || s is "S-1-5-18" or "S-1-5-32-544";
        var access = new DirectoryInfo(path).GetAccessControl();
        var rules = access.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
        Wire.Require(Trusted(access.GetOwner(typeof(SecurityIdentifier))?.Value ?? "")
            && rules.All(rule => rule.AccessControlType != AccessControlType.Allow || Trusted(rule.IdentityReference.Value)),
            "Use an operator-only Windows folder with no unrelated grants.");
    }

    internal static SealedHandoff Seal(string plan, string expected, string output, X509Certificate2 cert)
    {
        var now = DateTimeOffset.UtcNow;
        using var held = new ApprovalInputs();
        held.Lock(plan);
        return SealVerified(Inspect(plan, now), expected, output, cert, now);
    }

    private static void RequireDecision(PlanData data, string expected) =>
        Wire.Require(Wire.Hash(expected) && data.Report.Holds.Length == 0 && data.Report.DecisionSha256 == expected,
            "Selection changed or qualification is incomplete. Review again.");

    private static SealedHandoff SealVerified(PlanData data, string expected, string output,
        X509Certificate2 cert, DateTimeOffset approved, bool requirePrivateRoot = false)
    {
        RequireDecision(data, expected);
        var (p, profile, report, evidence, proofs, length) = data;
        Wire.Require(cert.GetCertHashString(HashAlgorithmName.SHA256) == p.OperatorSha256
            && cert.HasPrivateKey && cert.NotBefore.ToUniversalTime() <= approved.UtcDateTime
            && cert.NotAfter.ToUniversalTime() >= p.WindowEndUtc.UtcDateTime, "Unrecognized or expiring approver.");
        var approval = new Approval(Approval.Connected, Guid.NewGuid(), p.Destination, p.RecoveryOwner,
            report.BaselineSha256, report.CandidateSha256, Wire.Digest(evidence), approved,
            p.WindowEndUtc, p.RecoveryMinutes, p.ObservationMinutes);
        approval.Check(Approval.Connected, p.Destination, approved);
        var parent = Path.GetDirectoryName(Path.GetFullPath(output)) ?? throw new InvalidDataException("Select a new folder.");
        CheckFolder(parent);
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Destination exists.");
        var folder = Path.Combine(parent, ".unsealed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "receipts"));
        CheckFolder(Path.Combine(folder, "receipts"));
        // Move unsigned files before creating either signature. A failed move cannot leave a usable order.
        void Copy(string path, string leaf, long limit, string digest)
        {
            using var source = Artifacts.Open(path, limit);
            var target = Path.Combine(folder, leaf);
            using (var destination = Create(target)) { source.CopyTo(destination); destination.Flush(true); }
            using var staged = Artifacts.Open(target, limit);
            Wire.Require(Wire.Digest(staged) == digest, "Payload changed during staging.");
        }
        void Write(string leaf, byte[] bytes)
        {
            using var stream = Create(Path.Combine(folder, leaf));
            stream.Write(bytes);
            stream.Flush(true);
        }
        foreach (var (leaf, source, limit) in PayloadCache.Sources(profile, p.Stable, p.Setup))
            Copy(source, leaf, limit, leaf switch
            {
                "baseline.json" => approval.BaselineSha256,
                "candidate.json" => approval.CandidateSha256,
                "installer.bin" => report.InstallerSha256,
                "desktop.bin" => report.NewDesktopSha256,
                "service.zip" => report.ServiceSha256,
                "stable.json" => report.StableSha256,
                "setup.bin" => report.SetupSha256,
                _ => throw new InvalidDataException("Payload has no digest.")
            });
        foreach (var name in Evidence.RequiredFor(p.UpgradeRoute))
            Copy(Path.Combine(proofs, name + ".bin"), Path.Combine("receipts", name + ".bin"),
                16L << 20, p.ReceiptSha256[name]);
        Write("evidence.json", evidence);
        var before = Release.Read(Artifacts.Read(Path.Combine(folder, "baseline.json")), profile.PublisherSha256, "stable");
        var after = Release.Read(Artifacts.Read(Path.Combine(folder, "candidate.json")), profile.PublisherSha256, "candidate");
        Wire.Read<Evidence>(evidence).Check(approval, before, after);
        byte[] Sign(byte[] content)
        {
            var cms = new SignedCms(new ContentInfo(content));
            cms.ComputeSignature(new CmsSigner(cert) {
                IncludeOption = X509IncludeOption.EndCertOnly, DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1")
            }, true);
            var result = cms.Encode();
            Wire.Require(Wire.VerifiedCms(result, p.OperatorSha256).SequenceEqual(content), "Signature readback failed.");
            return result;
        }
        var final = Path.GetFullPath(output);
        if (requirePrivateRoot && OperatingSystem.IsWindows())
            PrivateWindowsRoot(folder);
        Directory.Move(folder, final);
        folder = final;
        var current = DateTimeOffset.UtcNow;
        Wire.Require(current >= approved && current < approval.LatestStart.AddMinutes(-p.ExpectedMinutes),
            "Insufficient time to accept delivery.");
        var signature = Sign(Wire.Write(approval));
        var domain = p.UpgradeRoute == Evidence.Staged && approval.EndUtc - approved > TimeSpan.FromHours(1)
            ? DeliverySeal.StagedWindowDomain : DeliverySeal.Domain;
        var seal = new DeliverySeal(domain, approval.OperationId, Wire.Digest(signature), expected,
            report.StableSha256, report.SetupSha256, length, report.TargetSha256, report.ProcedureSha256,
            p.ExpectedMinutes, approval.EndUtc);
        seal.RequireCanStart(approval, signature, current, p.UpgradeRoute);
        var link = Sign(Wire.Write(seal));
        Write("distribution.p7m", link);
        var pending = Path.Combine(folder, ".pending-" + approval.OperationId.ToString("N"));
        using (var stream = Create(pending))
        {
            try
            {
                stream.Write(signature);
                stream.Flush(true);
            }
            catch
            {
                stream.SetLength(0);
                throw;
            }
        }
        try
        {
            var last = DateTimeOffset.UtcNow;
            Wire.Require(last >= current, "Clock moved backwards.");
            seal.RequireCanStart(approval, signature, last, p.UpgradeRoute);
            File.Move(pending, Path.Combine(folder, "approval.p7m"));
        }
        catch
        {
            // Only the private pending file created for this operation can be removed.
            File.Delete(pending);
            throw;
        }
        return new(approval.OperationId, approval.CandidateSha256, p.Destination, seal.ApprovalSha256,
            Wire.Digest(link), seal.LastStart(approval), seal.DeadlineUtc);
    }

    private static void CheckFolder(string parent)
    {
        Practice.RequireLocal(parent);
        for (var d = new DirectoryInfo(parent); d != null; d = d.Parent)
            Wire.Require(d.Exists && !d.Attributes.HasFlag(FileAttributes.ReparsePoint), "Use a private local parent.");
    }

    private static FileStream Create(string path) =>
        new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.WriteThrough);
}
