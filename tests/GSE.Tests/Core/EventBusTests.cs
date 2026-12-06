using GSE.Core.Bridge;

namespace GSE.Tests.Core;

public class EventBusTests
{
    [Fact]
    public void EventBus_PubSub_And_Dispose_WorkCorrectly()
    {
        var bus = new GseEventBus();
        int count1 = 0;
        int count2 = 0;

        var sub1 = bus.Subscribe<NavigateToWorkspaceEvent>(_ => count1++);
        var sub2 = bus.Subscribe<NavigateToWorkspaceEvent>(_ => count2++);

        bus.Publish(new NavigateToWorkspaceEvent(WorkspaceTab.SaveDiff));
        Assert.Equal(1, count1);
        Assert.Equal(1, count2);

        sub1.Dispose();
        bus.Publish(new NavigateToWorkspaceEvent(WorkspaceTab.DaedalusVisualizer));
        Assert.Equal(1, count1);
        Assert.Equal(2, count2);

        sub2.Dispose();
    }

    [Fact]
    public async Task EventBus_IsThreadSafe_UnderConcurrentPublishAndSubscribe()
    {
        var bus = new GseEventBus();
        int received = 0;

        var tasks = Enumerable.Range(0, 16).Select(i => Task.Run(() =>
        {
            using var sub = bus.Subscribe<LanguageChangedEvent>(_ => Interlocked.Increment(ref received));
            for (int j = 0; j < 25; j++)
                bus.Publish(new LanguageChangedEvent($"Lang{i}"));
        }));

        await Task.WhenAll(tasks);
        Assert.True(received > 0);
    }
}
