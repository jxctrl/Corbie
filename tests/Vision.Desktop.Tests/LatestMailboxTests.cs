using Vision.Desktop.Video;

namespace Vision.Desktop.Tests;

public class LatestMailboxTests
{
    [Fact]
    public void Take_ReturnsTheNewestItem_AndPostHandsBackTheReplacedOne()
    {
        using var box = new LatestMailbox<string>();

        Assert.Null(box.Post("frame 1"));
        Assert.Equal("frame 1", box.Post("frame 2"));   // frame 1 was never taken: it is handed back for reuse
        Assert.Equal("frame 2", box.Post("frame 3"));

        Assert.Equal("frame 3", box.Take());
    }

    [Fact]
    public async Task Take_BlocksUntilSomethingIsPosted()
    {
        using var box = new LatestMailbox<string>();
        var taker = Task.Run(box.Take);

        await Assert.ThrowsAsync<TimeoutException>(() => taker.WaitAsync(TimeSpan.FromMilliseconds(150)));
        box.Post("late frame");

        Assert.Equal("late frame", await taker.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task ABusyConsumer_IsKeptSaturated_NotStarvedEveryOtherFrame()
    {
        // A consumer that needs 40 ms per frame against a producer posting every 33 ms. Dropping arrivals while it is
        // busy would let it process every other frame (about 15 fps); the mailbox keeps it saturated (about 25 fps).
        using var box = new LatestMailbox<string>();
        int processed = 0;
        var consumer = Task.Run(() =>
        {
            while (box.Take() is { })
            {
                Thread.Sleep(40);
                Interlocked.Increment(ref processed);
            }
        });

        for (int i = 1; i <= 60; i++)
        {
            box.Post("frame " + i);
            Thread.Sleep(33);
        }

        box.Close();
        await consumer.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.InRange(processed, 38, 60);
    }

    [Fact]
    public async Task Close_ReleasesAWaitingConsumer()
    {
        using var box = new LatestMailbox<string>();
        var taker = Task.Run(box.Take);

        box.Close();

        Assert.Null(await taker.WaitAsync(TimeSpan.FromSeconds(2)));
    }
}

public class LatestMailboxTimedTakeTests
{
    [Fact]
    public void TimedTake_ReturnsTimeout_WhenNothingArrives()
    {
        using var box = new LatestMailbox<string>();

        var result = box.Take(TimeSpan.FromMilliseconds(60), out var item);

        Assert.Equal(TakeResult.Timeout, result);
        Assert.Null(item);
    }

    [Fact]
    public void TimedTake_ReturnsTheWaitingItem_Immediately()
    {
        using var box = new LatestMailbox<string>();
        box.Post("frame");

        var result = box.Take(TimeSpan.FromSeconds(5), out var item);

        Assert.Equal(TakeResult.Item, result);
        Assert.Equal("frame", item);
    }

    [Fact]
    public async Task TimedTake_WakesWhenAnItemIsPostedMidWait()
    {
        using var box = new LatestMailbox<string>();
        var taker = Task.Run(() =>
        {
            var result = box.Take(TimeSpan.FromSeconds(5), out var item);
            return (result, item);
        });

        await Task.Delay(80);
        box.Post("late");

        var (result, item) = await taker.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(TakeResult.Item, result);
        Assert.Equal("late", item);
    }

    [Fact]
    public async Task TimedTake_ReportsClosed_AndIgnoresAStaleSignal()
    {
        using var box = new LatestMailbox<string>();
        box.Post("a");
        Assert.Equal(TakeResult.Item, box.Take(TimeSpan.Zero, out _));   // taken without waiting: the signal is now stale
        Assert.Equal(TakeResult.Timeout, box.Take(TimeSpan.FromMilliseconds(40), out _));

        var taker = Task.Run(() => box.Take(TimeSpan.FromSeconds(5), out _));
        box.Close();

        Assert.Equal(TakeResult.Closed, await taker.WaitAsync(TimeSpan.FromSeconds(2)));
    }
}

public class RepeatPlanTests
{
    [Theory]
    [InlineData(33.3)]   // 30 fps camera
    [InlineData(40)]     // 25 fps
    [InlineData(45)]     // 22 fps: jitter must not cause doubled frames
    [InlineData(50)]     // 20 fps
    public void AFastEnoughCamera_GetsNoRepeats(double periodMs) =>
        Assert.Equal(1, RepeatPlan.For(periodMs).Outputs);

    [Theory]
    [InlineData(66.7, 2)]    // 15 fps
    [InlineData(80, 2)]      // 12.5 fps
    [InlineData(100, 3)]     // 10 fps: the dim-room webcam
    [InlineData(133.3, 4)]   // 7.5 fps
    public void ASlowCamera_IsFilledUpToTheOutputRate(double periodMs, int outputs)
    {
        var plan = RepeatPlan.For(periodMs);

        Assert.Equal(outputs, plan.Outputs);
        Assert.InRange(plan.IntervalMs, 0, 1000 / 20.0);
    }

    [Fact]
    public void ACameraAtAboutOneFps_IsCapped_SoARunawayPeriodCannotMakeEightyRepeats()
    {
        var (outputs, interval) = RepeatPlan.For(1000);

        Assert.Equal(8, outputs);
        Assert.Equal(125, interval, precision: 6);
    }

    [Fact]
    public void TheOutputsAreSpacedEvenlyAcrossTheCameraPeriod()
    {
        var (outputs, interval) = RepeatPlan.For(100);

        Assert.Equal(100, outputs * interval, precision: 6);
        Assert.InRange(interval, 30, 36);   // ~30 fps
    }
}
