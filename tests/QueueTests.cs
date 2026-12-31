using Companion.Protocol;
using Companion.Releases;

public sealed class QueueTests
{
    private static Update Item(int n) => new($"1.0.{n}", Wire.Digest(BitConverter.GetBytes(n)));

    [Fact]
    public void BurstKeepsPinnedTrialAndOnlyNewestWaitingRelease()
    {
        var queue = TrialQueue.Empty.Offer(Item(1)).PinWaiting();
        for (var n = 2; n <= 11; n++) queue = queue.Offer(Item(n));
        Assert.Equal(Item(1), queue.Pinned);
        Assert.Equal(Item(11), queue.Waiting);
        Assert.Equal(queue, queue.Offer(Item(9)));
        Assert.Throws<InvalidOperationException>(() => queue.PinWaiting());
        Assert.Equal(Item(11), queue.Unpin().PinWaiting().Pinned);
    }

    [Fact]
    public void ReusingAVersionForNewBytesBlocksIntake()
    {
        var queue = TrialQueue.Empty.Offer(Item(2));
        Assert.Throws<InvalidDataException>(() => queue.Offer(Item(2) with { RecordSha256 = Item(3).RecordSha256 }));
    }

    [Fact]
    public void AChangeDuringDownloadCannotReplaceTheSelectedRecord()
    {
        var queue = TrialQueue.Empty.Offer(Item(2));
        Assert.Throws<InvalidDataException>(() => queue.ConfirmDownload(Item(2), Item(3)));
        Assert.Equal(Item(2), queue.Waiting);
    }
}
