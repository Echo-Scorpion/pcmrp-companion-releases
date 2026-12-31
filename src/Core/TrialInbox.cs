using Companion.Protocol;
using System.Text;

namespace Companion.Releases;

public sealed record WatchProfile(string Inbox, string Baseline, string PublisherSha256, string[] ReviewedManifests)
{
    public static WatchProfile Load(string path) => Parse(path, Artifacts.Read(path));

    public static WatchProfile Parse(string path, byte[] record)
    {
        var profile = Wire.Read<WatchProfile>(record);
        var parent = Path.GetDirectoryName(Path.GetFullPath(path))!;
        return profile with
        {
            Inbox = Path.GetFullPath(profile.Inbox, parent),
            Baseline = Path.GetFullPath(profile.Baseline, parent)
        };
    }
}

// Poll only a deliberately selected folder containing signed candidate bytes.
// There is no installer launch or service call in this class.
public sealed class InboxPendingException(string message) : IOException(message);

public sealed class TrialInbox
{
    private static readonly string[] Files = ["candidate.json", "installer.bin", "desktop.bin", "service.zip"];
    private const string Marker = ".releases-owned-v1";
    private readonly string cache;
    private readonly string owner;
    private readonly WatchProfile profile;
    private string Index => Path.Combine(cache, "queue.json");
    private sealed record Catalog(string Publisher, string BaselineDigest, TrialQueue Queue);

    public TrialInbox(WatchProfile profile, string cache)
    {
        this.cache = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cache));
        this.profile = profile with { Inbox = Path.GetFullPath(profile.Inbox), Baseline = Path.GetFullPath(profile.Baseline) };
        owner = Wire.Digest(Encoding.UTF8.GetBytes(this.cache));
        Wire.Require(!Under(this.cache, this.profile.Inbox) && !Under(this.profile.Inbox, this.cache)
            && !Under(this.profile.Baseline, this.cache), "Choose a dedicated cache outside the input folders.");
        foreach (var dir in new[] { this.cache, profile.Inbox, Path.GetDirectoryName(Path.GetFullPath(profile.Baseline))! })
            Practice.RequireLocal(dir);
        Wire.Require(Wire.Hash(profile.PublisherSha256) && profile.ReviewedManifests.All(Wire.Hash),
            "Invalid publisher or reviewed manifest selection.");
    }

    private static bool Under(string path, string root)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private void Own(string folder, Update item)
    {
        using var file = new FileStream(Path.Combine(folder, Marker), FileMode.CreateNew, FileAccess.Write);
        file.Write(Encoding.UTF8.GetBytes(owner + "-" + item.RecordSha256));
        file.Flush(true);
    }

    private void RequireOwned(string folder, Update item)
    {
        var file = Path.Combine(folder, Marker);
        Wire.Require(File.Exists(file) && Encoding.UTF8.GetString(Artifacts.Read(file, 256)) == owner + "-" + item.RecordSha256,
            "Unrecognized cache entry. Keep the files and select a new cache.");
    }

    private FileStream Acquire()
    {
        Practice.RequireLocal(cache);
        Directory.CreateDirectory(cache);
        Practice.RequireLocal(cache);
        var gate = Path.Combine(cache, "queue.lock");
        if (File.Exists(gate))
            Wire.Require(!File.GetAttributes(gate).HasFlag(FileAttributes.ReparsePoint), "Linked lock refused.");
        return new FileStream(gate, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private (string Id, Release Baseline) CurrentBaseline()
    {
        var bytes = Artifacts.Read(profile.Baseline, 65536);
        return (Wire.Digest(bytes), Release.Read(bytes, profile.PublisherSha256, "stable"));
    }

    private (Update Item, Release Trial) Candidate(string folder, Release baseline)
    {
        var raw = Artifacts.Read(Path.Combine(folder, "candidate.json"), 65536);
        var release = Release.Read(raw, profile.PublisherSha256, "candidate");
        _ = release.ChangesService(baseline);
        Wire.Require(profile.ReviewedManifests.Contains(release.BackendManifestSha256),
            "This service manifest is still awaiting independent review.");
        return (new(release.Version, Wire.Digest(raw)), release);
    }

    private TrialQueue Read(string baseline)
    {
        if (!File.Exists(Index)) return TrialQueue.Empty;
        var state = Wire.Read<Catalog>(Artifacts.Read(Index));
        Wire.Require(state.Publisher == profile.PublisherSha256 && state.BaselineDigest == baseline,
            "Previous baseline or publisher changed. Review the new baseline and use a new profile filename with a separate cache.");
        _ = state.Queue.Waiting?.Number();
        _ = state.Queue.Pinned?.Number();
        return state.Queue;
    }

    public TrialQueue Read()
    {
        using var gate = Acquire();
        return Read(CurrentBaseline().Id);
    }

    private void Commit(TrialQueue queue, string baseline)
    {
        Wire.Require(CurrentBaseline().Id == baseline, "Baseline changed during staging.");
        var tmp = Path.Combine(cache, "queue-" + Guid.NewGuid().ToString("N") + ".tmp");
        using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            f.Write(Wire.Write(new Catalog(profile.PublisherSha256, baseline, queue)));
            f.Flush(true);
        }
        File.Move(tmp, Index, true);
    }

    private Inspection Inspect(Update item, string folder, Release stable)
    {
        var selected = Candidate(folder, stable);
        Wire.Require(selected.Item == item, "Staged record no longer matches its selection.");
        var a = new ArtifactPaths(Path.Combine(folder, Files[1]), Path.Combine(folder, Files[2]), Path.Combine(folder, Files[3]));
        var inspection = new ReviewInput(Path.Combine(folder, Files[0]), profile.Baseline, a,
            profile.PublisherSha256, selected.Trial.BackendManifestSha256).Inspect();
        Wire.Require(inspection.CandidateRecordSha256 == item.RecordSha256, "Staged candidate changed.");
        return inspection;
    }

    private Inspection Staged(Update item, Release stable)
    {
        var folder = Path.Combine(cache, item.RecordSha256);
        RequireOwned(folder, item);
        return Inspect(item, folder, stable);
    }

    private TrialQueue Expected(TrialQueue expected, string baseline)
    {
        var actual = Read(baseline);
        Wire.Require(expected == actual, "Another window changed the selection. Refresh and review the queue.");
        return actual;
    }

    public Inspection InspectCurrent(TrialQueue expected)
    {
        using var gate = Acquire();
        var baseline = CurrentBaseline();
        var queue = Expected(expected, baseline.Id);
        var item = queue.Pinned ?? queue.Waiting ?? throw new InvalidOperationException("No staged trial.");
        var info = Staged(item, baseline.Baseline);
        Wire.Require(info.StableRecordSha256 == baseline.Id, "Baseline changed during inspection.");
        return info;
    }

    public TrialQueue SetPin(bool pinned, TrialQueue expected)
    {
        using var gate = Acquire();
        var baseline = CurrentBaseline();
        var old = Expected(expected, baseline.Id);
        var next = pinned ? old.PinWaiting() : old.Unpin();
        if (next.Pinned is { } item)
            _ = Staged(item, baseline.Baseline);
        Commit(next, baseline.Id);
        RetireIfReplaced(old.Pinned, next, baseline.Baseline);
        return next;
    }

    public TrialQueue Refresh(CancellationToken cancel = default)
    {
        using var gate = Acquire();
        var baseline = CurrentBaseline();
        var old = Read(baseline.Id);
        var paths = Files.Select(file => Path.Combine(profile.Inbox, file));
        if (paths.Any(path => !File.Exists(path)))
            throw new InboxPendingException("Waiting for the complete local transfer. The previous queue is unchanged.");
        var incoming = Candidate(profile.Inbox, baseline.Baseline);
        var next = old.Offer(incoming.Item);
        if (next == old)
        {
            foreach (var queued in new[] { old.Pinned, old.Waiting })
            {
                if (queued == null) continue;
                cancel.ThrowIfCancellationRequested();
                _ = Staged(queued, baseline.Baseline);
            }
            Wire.Require(CurrentBaseline().Id == baseline.Id, "Baseline changed during inspection.");
            return old;
        }
        var final = Path.Combine(cache, incoming.Item.RecordSha256);
        if (!Directory.Exists(final))
        {
            var tmp = Directory.CreateDirectory(Path.Combine(cache, ".incoming-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var buffer = new byte[256 * 1024];
                foreach (var file in Files)
                {
                    var limit = file switch { "candidate.json" => 65536L, "service.zip" => 4L << 30, _ => Release.InstallerLimit };
                    using var input = Artifacts.Open(Path.Combine(profile.Inbox, file), limit);
                    using var output = new FileStream(Path.Combine(tmp, file), FileMode.CreateNew, FileAccess.Write);
                    int count;
                    while ((count = input.Read(buffer)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, count);
                    }
                    output.Flush(true);
                }
                _ = Inspect(incoming.Item, tmp, baseline.Baseline);
                cancel.ThrowIfCancellationRequested();
                next.ConfirmDownload(incoming.Item, Candidate(profile.Inbox, baseline.Baseline).Item);
                Own(tmp, incoming.Item);
                Directory.Move(tmp, final);
            }
            finally
            {
                if (Directory.Exists(tmp)) RemoveKnownFiles(tmp);
            }
        }
        else _ = Staged(incoming.Item, baseline.Baseline);
        cancel.ThrowIfCancellationRequested();
        next.ConfirmDownload(incoming.Item, Candidate(profile.Inbox, baseline.Baseline).Item);
        Commit(next, baseline.Id);
        RetireIfReplaced(old.Waiting, next, baseline.Baseline);
        return next;
    }

    private void RetireIfReplaced(Update? former, TrialQueue next, Release stable)
    {
        if (former == null || former == next.Pinned || former == next.Waiting) return;
        var dir = Path.Combine(cache, former.RecordSha256);
        if (!Directory.Exists(dir)) return;
        // Check that the expected release is intact. Never remove unrelated files or unknown revisions.
        try
        {
            RequireOwned(dir, former);
            if (Directory.EnumerateFileSystemEntries(dir).Any(file =>
                Path.GetFileName(file) != Marker && !Files.Contains(Path.GetFileName(file)))) return;
            _ = Inspect(former, dir, stable);
            RequireOwned(dir, former);
            RemoveKnownFiles(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Retain ambiguous files. They are not referenced by the new queue.
        }
    }

    private static void RemoveKnownFiles(string dir)
    {
        Practice.RequireLocal(dir);
        foreach (var name in Files) File.Delete(Path.Combine(dir, name));
        File.Delete(Path.Combine(dir, Marker));
        if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }
}
