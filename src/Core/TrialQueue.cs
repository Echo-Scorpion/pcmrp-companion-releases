using Companion.Protocol;

namespace Companion.Releases;

public sealed record Update(string Version, string RecordSha256)
{
    public Version Number()
    {
        Wire.Require(Wire.VersionString(Version) && Wire.Hash(RecordSha256), "Invalid queued release.");
        return System.Version.Parse(Version);
    }
}

public sealed record TrialQueue(Update? Pinned, Update? Waiting)
{
    public static TrialQueue Empty => new(null, null);
    public TrialQueue PinWaiting()
    {
        if (Pinned != null || Waiting == null) throw new InvalidOperationException("No unpinned selection.");
        return new(Waiting, null);
    }

    public TrialQueue Unpin() => new(null, Waiting ?? Pinned);

    public TrialQueue Offer(Update incoming)
    {
        var version = incoming.Number();
        foreach (var known in new[] { Pinned, Waiting })
        {
            if (known == null) continue;
            Wire.Require(known.Version != incoming.Version || known == incoming,
                "Same version, different release record. Stop and investigate.");
            if (known.Number() >= version) return this;
        }
        return this with { Waiting = incoming };
    }

    public void ConfirmDownload(Update selected, Update observed)
    {
        Wire.Require(selected == observed && selected == Waiting, "The release changed while staging. Refresh the inbox.");
    }
}
