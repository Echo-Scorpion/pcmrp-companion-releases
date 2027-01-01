using Companion.Protocol;

namespace Companion.Releases;

// Acquire before the last inspection. Keep the exact source files open until the order
// is published or the entire signing attempt has failed. Signing runs only on Windows.
internal sealed class ApprovalInputs : IDisposable
{
    private readonly List<FileStream> files = [];

    internal void Lock(string plan)
    {
        var root = Path.GetDirectoryName(Path.GetFullPath(plan))!;
        string Hold(string path, long limit, string? folder = null)
        {
            var full = Path.GetFullPath(path, folder ?? root);
            Practice.RequireLocal(Path.GetDirectoryName(full)!);
            files.Add(Artifacts.Open(full, limit));
            return full;
        }
        var input = Wire.Read<HandoffPlan>(Artifacts.Read(Hold(Path.GetFullPath(plan), 262144)));
        var profile = ReviewInput.Load(Hold(input.ReviewProfile, 262144));
        var index = Hold(input.Observations, 262144);
        var evidence = Wire.Read<EvidenceIndex>(Artifacts.Read(index));
        foreach (var observation in evidence.Observations)
            Hold(observation.File, 16L << 20, Path.GetDirectoryName(index));
        foreach (var id in Evidence.RequiredFor(input.UpgradeRoute))
            Hold(Path.Combine(input.Receipts, id + ".bin"), 16L << 20);
        foreach (var (_, source, limit) in PayloadCache.Sources(profile, input.Stable, input.Setup))
            Hold(source, limit);
        if (profile.PreviousService is { } old) Hold(old.Archive, 4L << 30);
    }

    public void Dispose()
    {
        foreach (var stream in files) stream.Dispose();
    }
}
