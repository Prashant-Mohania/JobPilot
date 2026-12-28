using CronExpressionDescriptor;
using NCrontab;

namespace JobPilot.Jobs;

/// <summary>Cron helpers for 6-field expressions (seconds first), the format JobPilot uses for every scheduler.</summary>
public static class Cron
{
    private static readonly CrontabSchedule.ParseOptions WithSeconds = new() { IncludingSeconds = true };

    public static bool TryParse(string? expression, out CrontabSchedule? schedule)
    {
        schedule = string.IsNullOrWhiteSpace(expression) ? null : CrontabSchedule.TryParse(Normalize(expression), WithSeconds);
        return schedule is not null;
    }

    public static void Validate(string? expression)
    {
        if (!TryParse(expression, out _))
        {
            throw new JobPilotValidationException(
                "That isn't a valid schedule. Use 6 fields with seconds first: sec min hour day month weekday, for example 0 */5 * * * *.");
        }
    }

    public static string Normalize(string expression) =>
        string.Join(' ', expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string Describe(string? expression, bool use24HourClock = true)
    {
        if (!TryParse(expression, out _))
        {
            return "Invalid schedule";
        }

        try
        {
            return ExpressionDescriptor.GetDescription(Normalize(expression!), new CronExpressionDescriptor.Options
            {
                Use24HourTimeFormat = use24HourClock,
                Verbose = false,
                ThrowExceptionOnParseError = false
            });
        }
        catch (FormatException)
        {
            return expression!;
        }
    }

    /// <summary>What to show for a schedule: the provider's own words when it has them, otherwise the cron in plain English.</summary>
    public static string Describe(RecurringJobSummary job, bool use24HourClock = true) =>
        job.ScheduleDescription ?? Describe(job.Cron, use24HourClock);

    /// <summary>Next occurrences after <paramref name="after"/>, evaluated in <paramref name="scheduleZone"/>, returned in UTC.</summary>
    public static IReadOnlyList<DateTimeOffset> Next(string? expression, DateTimeOffset after, TimeZoneInfo scheduleZone, int count)
    {
        if (!TryParse(expression, out var schedule) || schedule is null)
        {
            return Array.Empty<DateTimeOffset>();
        }

        var results = new List<DateTimeOffset>(count);
        var local = TimeZoneInfo.ConvertTime(after, scheduleZone).DateTime;
        var guard = 0;
        while (results.Count < count && guard++ < count * 4)
        {
            local = schedule.GetNextOccurrence(local);
            if (scheduleZone.IsInvalidTime(local))
            {
                continue; // skipped by a DST jump
            }

            var offset = scheduleZone.GetUtcOffset(local);
            results.Add(new DateTimeOffset(local, offset).ToUniversalTime());
        }

        return results;
    }

    public static DateTimeOffset? NextOne(string? expression, DateTimeOffset after, TimeZoneInfo scheduleZone) =>
        Next(expression, after, scheduleZone, 1) is { Count: > 0 } next ? next[0] : null;
}
