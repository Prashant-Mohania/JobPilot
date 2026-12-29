using JobPilot.Providers;
using Microsoft.Extensions.Caching.Memory;

namespace JobPilot.Jobs;

/// <summary>
/// Remembers the finished days of the runs-per-day chart for a few minutes. Only today's numbers move, so a refresh
/// shouldn't count two weeks of history again.
/// </summary>
public sealed class PastDayCache
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(5);
    private readonly IMemoryCache _cache;

    public PastDayCache(IMemoryCache cache)
    {
        _cache = cache;
    }

    /// <summary>One bucket per day, oldest first. <paramref name="count"/> counts the runs that finished in a range.</summary>
    public async Task<IReadOnlyList<TimelineBucket>> GetDaysAsync(string provider, int days, TimeZoneInfo timeZone, IReadOnlyCollection<string>? allowedFunctions,
        Func<TimeRange, Task<TimelineBucket>> count)
    {
        var scope = allowedFunctions is null ? null : string.Join('\n', allowedFunctions.OrderBy(f => f, StringComparer.Ordinal));
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timeZone).Date;
        DateTimeOffset StartOf(DateTime day) => new(day, timeZone.GetUtcOffset(day));

        var buckets = new List<TimelineBucket>(days);
        for (var day = today.AddDays(1 - days); day <= today; day = day.AddDays(1))
        {
            var range = new TimeRange(StartOf(day), StartOf(day.AddDays(1)));
            var key = (nameof(PastDayCache), provider, range, scope);
            if (day == today || !_cache.TryGetValue(key, out TimelineBucket? bucket) || bucket is null)
            {
                bucket = await count(range);
                if (day < today)
                {
                    _cache.Set(key, bucket, KeepFor);
                }
            }

            buckets.Add(bucket);
        }

        return buckets;
    }
}
