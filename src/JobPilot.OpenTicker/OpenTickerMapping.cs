using System.Text.Json;
using JobPilot.Jobs;
using OpenTicker.Utilities;
using OpenTicker.Utilities.Enums;

namespace JobPilot.OpenTicker;

internal static class OpenTickerMapping
{
    /// <summary>A chain's name and description are stored together as its first job's description.</summary>
    public const string NameSeparator = " — ";

    public static (string Name, string? Description) SplitName(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return ("Untitled chain", null);
        }

        var index = stored.IndexOf(NameSeparator, StringComparison.Ordinal);
        return index < 0 ? (stored, null) : (stored[..index], stored[(index + NameSeparator.Length)..]);
    }

    public static JobStatus ToJobStatus(TickerStatus status) => status switch
    {
        TickerStatus.Idle => JobStatus.Scheduled,
        TickerStatus.Queued => JobStatus.Queued,
        TickerStatus.InProgress => JobStatus.Running,
        TickerStatus.Done => JobStatus.Succeeded,
        TickerStatus.DueDone => JobStatus.Succeeded, // ran late (after its due time) but succeeded
        TickerStatus.Failed => JobStatus.Failed,
        TickerStatus.Cancelled => JobStatus.Cancelled,
        TickerStatus.Skipped => JobStatus.Skipped,
        _ => JobStatus.Scheduled
    };

    public static List<TickerStatus> ToTickerStatuses(JobStatus status) => status switch
    {
        JobStatus.Scheduled => new() { TickerStatus.Idle },
        JobStatus.Queued => new() { TickerStatus.Queued },
        JobStatus.Running => new() { TickerStatus.InProgress },
        JobStatus.Succeeded => new() { TickerStatus.Done, TickerStatus.DueDone },
        JobStatus.Failed => new() { TickerStatus.Failed },
        JobStatus.Cancelled => new() { TickerStatus.Cancelled },
        JobStatus.Skipped => new() { TickerStatus.Skipped },
        _ => new()
    };

    public static readonly List<TickerStatus> Finished = new()
    {
        TickerStatus.Done, TickerStatus.DueDone, TickerStatus.Failed, TickerStatus.Cancelled, TickerStatus.Skipped
    };

    public static bool IsFinished(TickerStatus status) => Finished.Contains(status);

    public static RunCondition ToRunCondition(StepCondition condition) => condition switch
    {
        StepCondition.OnSuccess => RunCondition.OnSuccess,
        StepCondition.OnFailure => RunCondition.OnFailure,
        StepCondition.OnCancelled => RunCondition.OnCancelled,
        StepCondition.OnFailureOrCancelled => RunCondition.OnFailureOrCancelled,
        StepCondition.Always => RunCondition.OnAnyCompletedStatus,
        _ => RunCondition.OnSuccess
    };

    public static StepCondition ToStepCondition(RunCondition? condition) => condition switch
    {
        RunCondition.OnFailure => StepCondition.OnFailure,
        RunCondition.OnCancelled => StepCondition.OnCancelled,
        RunCondition.OnFailureOrCancelled => StepCondition.OnFailureOrCancelled,
        RunCondition.OnAnyCompletedStatus => StepCondition.Always,
        _ => StepCondition.OnSuccess
    };

    public static JobPriority ToPriority(TickerTaskPriority priority) => priority switch
    {
        TickerTaskPriority.Low => JobPriority.Low,
        TickerTaskPriority.High => JobPriority.High,
        TickerTaskPriority.LongRunning => JobPriority.LongRunning,
        _ => JobPriority.Normal
    };

    /// <summary>OpenTicker stores UTC <see cref="DateTime"/>s; some databases return them with an unspecified kind.</summary>
    public static DateTimeOffset Utc(DateTime value) =>
        new(value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc));

    public static DateTimeOffset? Utc(DateTime? value) => value is null ? null : Utc(value.Value);

    public static byte[]? EncodeArguments(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return TickerHelper.CreateTickerRequest(document.RootElement.Clone());
    }

    public static string? DecodeArguments(byte[]? request)
    {
        if (request is null || request.Length == 0)
        {
            return null;
        }

        try
        {
            var text = TickerHelper.ReadTickerRequestAsString(request);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception)
        {
            return $"<{request.Length} bytes that could not be read as JSON>";
        }
    }

    /// <summary>OpenTicker stores either plain text or <c>{"Message": "...", "StackTrace": "..."}</c>.</summary>
    public static (string? Message, string? StackTrace) ParseError(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return (null, null);
        }

        if (stored.TrimStart().StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(stored);
                var root = doc.RootElement;
                var message = root.TryGetProperty("Message", out var m) ? m.GetString() : null;
                var stack = root.TryGetProperty("StackTrace", out var s) ? s.GetString() : null;
                if (message is not null)
                {
                    return (message, stack);
                }
            }
            catch (JsonException)
            {
                // not JSON after all
            }
        }

        return (stored, null);
    }

    public static IReadOnlyList<int> Intervals(int[]? intervals) => intervals ?? Array.Empty<int>();

    public static int[]? Intervals(IReadOnlyList<int>? intervals) => intervals is { Count: > 0 } ? intervals.ToArray() : null;

    public static TimeSpan? Duration(long elapsedMilliseconds) => elapsedMilliseconds > 0 ? TimeSpan.FromMilliseconds(elapsedMilliseconds) : null;
}
