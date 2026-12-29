using JobPilot.Web.Services;

namespace JobPilot.Web.ComponentTests;

public class RefreshThrottleTests
{
    [Fact]
    public async Task Refreshes_at_once_then_once_more_for_everything_that_came_meanwhile()
    {
        var refreshes = 0;
        using var throttle = new RefreshThrottle(() => Task.FromResult(++refreshes), TimeSpan.FromMilliseconds(200));
        for (var i = 0; i < 50; i++)
        {
            throttle.Request();
        }

        Assert.Equal(1, refreshes);
        await Task.Delay(600);
        Assert.Equal(2, refreshes);
    }

    [Fact]
    public async Task Keeps_working_after_a_failure_and_stops_when_the_page_closes()
    {
        var refreshes = 0;
        var throttle = new RefreshThrottle(() => ++refreshes == 1 ? throw new InvalidOperationException() : Task.CompletedTask, TimeSpan.FromMilliseconds(50));
        throttle.Request();
        await Task.Delay(200);
        throttle.Request();
        await Task.Delay(200);
        Assert.Equal(2, refreshes);

        throttle.Dispose();
        throttle.Request();
        await Task.Delay(200);
        Assert.Equal(2, refreshes);
    }
}
