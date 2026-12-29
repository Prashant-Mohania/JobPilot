using JobPilot.Providers;
using JobPilot.Redis;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot;

/// <summary>Settings for live updates through Redis.</summary>
public sealed class RedisLiveUpdateOptions
{
    /// <summary>
    /// The Redis channel changes are sent on. Give each environment or app its own when they share a Redis server; servers of the
    /// same app must use the same one.
    /// </summary>
    public string ChannelName { get; set; } = "jobpilot:changes";
}

public static class RedisLiveUpdateExtensions
{
    /// <summary>
    /// Sends job changes between servers through Redis, so dashboards show jobs that run on other servers as they happen. Call it
    /// on every server: those with the dashboard and those that only run jobs. The messages hold job
    /// names, descriptions, statuses, times and server names, never arguments or error texts. If Redis is down, jobs aren't affected,
    /// but dashboards miss what other servers do until they are reloaded.
    /// </summary>
    /// <param name="configuration">A StackExchange.Redis connection string, for example <c>localhost:6379</c>.</param>
    public static JobPilotBuilder UseRedisLiveUpdates(this JobPilotBuilder builder, string configuration, Action<RedisLiveUpdateOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration);
        var options = new RedisLiveUpdateOptions();
        configure?.Invoke(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ChannelName);
        builder.Services.AddSingleton<IJobChangeChannel>(_ => new RedisJobChangeChannel(configuration, options.ChannelName));
        return builder;
    }
}
