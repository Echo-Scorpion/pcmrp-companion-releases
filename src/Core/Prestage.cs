using Companion.Protocol;
using System.Runtime.Versioning;

namespace Companion.Releases;

public static class Prestage
{
    [SupportedOSPlatform("windows")]
    public static CacheReport PrepareWindows(string plan, string output)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        return Prepare(plan, output, true);
    }

    // Only the seven selected payload files may leave this step. The receipt set and
    // the production order are handled exclusively by the separate approval workflow.
    internal static CacheReport Prepare(string plan, string output, bool windows = false)
    {
        var destination = Path.GetFullPath(output);
        var parent = Path.GetDirectoryName(destination) ?? throw new InvalidDataException("Use a new local folder.");
        Practice.RequireLocal(parent);
        if (!Directory.Exists(parent) || File.Exists(destination) || Directory.Exists(destination))
            throw new IOException("Select a new folder in an existing private parent.");
        if (windows && OperatingSystem.IsWindows()) Handoff.PrivateWindowsRoot(parent);

        using var held = Artifacts.Open(plan, 262144);
        var bytes = Artifacts.Read(plan);
        var p = Wire.Read<HandoffPlan>(bytes);
        string PathFor(string value) => Path.GetFullPath(value, Path.GetDirectoryName(Path.GetFullPath(plan))!);
        var profile = PathFor(p.ReviewProfile);
        using var pin = Artifacts.Open(profile, 262144);
        var sourceProfile = Artifacts.Read(profile);
        var inputs = ReviewInput.Load(profile);
        var inspection = inputs.Inspect();
        var signedStable = Artifacts.Read(PathFor(p.Stable), 65536);
        inspection.Candidate.RequirePromotion(Release.Read(signedStable, inputs.PublisherSha256, "stable"));
        using var setup = Artifacts.Open(PathFor(p.Setup), DeliverySeal.SetupLimit);
        Wire.Require(Wire.Digest(setup) == p.SetupSha256, "The selected shared installer changed.");

        var work = Path.Combine(parent, ".preparing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        if (windows && OperatingSystem.IsWindows()) Handoff.PrivateWindowsRoot(work);
        void Copy(string source, string leaf, long maximum)
        {
            using var file = Artifacts.Open(source, maximum);
            using var dest = new FileStream(Path.Combine(work, leaf), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.CopyTo(dest);
            dest.Flush(true);
        }
        Copy(inputs.Candidate, "candidate.json", 65536);
        Copy(inputs.Baseline, "baseline.json", 65536);
        Copy(PathFor(p.Stable), "stable.json", 65536);
        Copy(inputs.Artifacts.Installer, "installer.bin", Release.InstallerLimit);
        Copy(inputs.Artifacts.Executable, "desktop.bin", Release.InstallerLimit);
        Copy(inputs.Artifacts.Backend, "service.zip", 4L << 30);
        Copy(PathFor(p.Setup), "setup.bin", DeliverySeal.SetupLimit);
        var verified = PayloadCache.Verify(work, inputs.PublisherSha256, inputs.ReviewedManifestSha256,
            inspection.StableRecordSha256, inspection.CandidateRecordSha256, Wire.Digest(signedStable), p.SetupSha256);
        Wire.Require(Artifacts.Read(plan).SequenceEqual(bytes) && Artifacts.Read(profile).SequenceEqual(sourceProfile),
            "The preparation plan changed.");
        Directory.Move(work, destination);
        if (windows && OperatingSystem.IsWindows()) Handoff.PrivateWindowsRoot(destination);
        return verified;
    }
}
