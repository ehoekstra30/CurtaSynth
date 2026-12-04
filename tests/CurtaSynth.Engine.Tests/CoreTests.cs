using CurtaSynth.Core;

namespace CurtaSynth.Engine.Tests;

public class CoreTests
{
    [Fact]
    public void SpscQueue_IsFifo_AndRejectsWhenFull()
    {
        var q = new SpscQueue<int>(4);
        for (int i = 0; i < 4; i++) Assert.True(q.TryEnqueue(i));
        Assert.False(q.TryEnqueue(99));

        for (int i = 0; i < 4; i++)
        {
            Assert.True(q.TryDequeue(out int v));
            Assert.Equal(i, v);
        }
        Assert.False(q.TryDequeue(out _));
    }

    [Fact]
    public async Task SpscQueue_SurvivesConcurrentProducerConsumer()
    {
        const int count = 200_000;
        var q = new SpscQueue<int>(64);
        var producer = Task.Run(() =>
        {
            for (int i = 0; i < count; i++)
                while (!q.TryEnqueue(i)) Thread.SpinWait(1);
        });

        int expected = 0;
        while (expected < count)
            if (q.TryDequeue(out int v)) Assert.Equal(expected++, v);
        await producer;
    }

    [Fact]
    public void SampleRing_ReturnsLatestSamplesOldestFirst()
    {
        var ring = new SampleRing(8);
        ring.Write([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
        var dest = new float[3];
        ring.ReadLatest(dest);
        Assert.Equal([8f, 9f, 10f], dest);
    }
}
