using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using JobPilot.Jobs;
using JobPilot.Providers;
using Quartz;

namespace JobPilot.Quartz;

internal static class QuartzMapping
{
    /// <summary>Quartz groups JobPilot uses for the jobs and triggers it creates.</summary>
    public const string JobGroupName = "jobpilot";
    public const string OneTimeGroup = "jobpilot.once";
    public const string RecurringGroup = "jobpilot.recurring";
    public const string RunNowGroup = "jobpilot.run";

    /// <summary>Job data keys JobPilot adds for itself. They never show up as arguments.</summary>
    public const string ReservedPrefix = "jobpilot.";
    public const string RecurringIdKey = "jobpilot.recurring";

    private const string UnreadableStart = "<not shown: ";

    /// <summary>A trigger key as one URL-safe id. Quartz names and groups can hold any character.</summary>
    public static string ToId(TriggerKey key) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(key.Group + "\n" + key.Name)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static TriggerKey? ToTriggerKey(string id)
    {
        var base64 = id.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
        var buffer = new byte[base64.Length];
        if (!Convert.TryFromBase64String(base64, buffer, out var length))
        {
            return null;
        }

        var parts = Encoding.UTF8.GetString(buffer, 0, length).Split('\n', 2);
        return parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0 ? new TriggerKey(parts[1], parts[0]) : null;
    }

    public static bool IsRecurring(ITrigger trigger) => trigger is not ISimpleTrigger { RepeatCount: 0 };

    /// <summary>
    /// JSON arguments as job data. Values are stored as strings, which every Quartz job store accepts;
    /// <c>GetInt</c>, <c>GetBoolean</c> and property injection convert them back.
    /// </summary>
    public static JobDataMap ToJobData(string? json)
    {
        var data = new JobDataMap();
        if (string.IsNullOrWhiteSpace(json))
        {
            return data;
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JobPilotValidationException("Quartz.NET jobs take named values. Write the arguments as a JSON object, for example {\"customerId\": \"42\"}.");
        }

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Name.StartsWith(ReservedPrefix, StringComparison.Ordinal))
            {
                throw new JobPilotValidationException($"Argument names can't start with '{ReservedPrefix}'.");
            }

            var value = property.Value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => property.Value.GetString(),
                _ => property.Value.GetRawText()
            };

            if (value is not null && value.StartsWith(UnreadableStart, StringComparison.Ordinal))
            {
                throw new JobPilotValidationException($"'{property.Name}' holds an object set in code that JobPilot can't write. Start this job from code instead.");
            }

            data[property.Name] = value!;
        }

        return data;
    }

    public static string? ToArgumentsJson(IDictionary<string, object> data)
    {
        var result = new JsonObject();
        foreach (var (key, value) in data.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!key.StartsWith(ReservedPrefix, StringComparison.Ordinal))
            {
                result[key] = value switch
                {
                    null => null,
                    string s => s,
                    IFormattable f and (IConvertible or Guid or DateTimeOffset or TimeSpan) => f.ToString(null, CultureInfo.InvariantCulture),
                    bool b => b ? "true" : "false",
                    _ => $"{UnreadableStart}{value.GetType().Name}>"
                };
            }
        }

        return result.Count == 0 ? null : result.ToJsonString();
    }

    public static JobSummary ToSummary(RunRecord run) => new(
        run.Id,
        run.Function,
        run.Description,
        run.Status,
        run.ScheduledFor,
        run.StartedAt,
        run.FinishedAt,
        Duration(run),
        run.Attempts,
        Math.Max(1, run.Attempts),
        run.Error,
        run.Worker,
        false,
        run.RecurringJobId is null ? null : "recurring:" + run.RecurringJobId);

    public static RecurringRun ToRecurringRun(RunRecord run) => new(
        run.Id,
        run.RecurringJobId ?? string.Empty,
        run.Status,
        run.ScheduledFor,
        run.StartedAt,
        Duration(run),
        run.Attempts,
        run.Error,
        null,
        run.Worker);

    private static TimeSpan? Duration(RunRecord run) =>
        run is { Status: JobStatus.Running, StartedAt: { } started } ? DateTimeOffset.UtcNow - started
        : run.DurationMs is { } ms ? TimeSpan.FromMilliseconds(ms)
        : null;
}
