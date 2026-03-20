using JobPilot.Core.Configuration;

namespace JobPilot.Web.Services;

public sealed class JobPilotTimeService
{
    private readonly TimeZoneInfo _defaultTimeZone;
    private TimeZoneInfo _selectedTimeZone;

    public JobPilotTimeService(JobPilotOptions options)
    {
        _defaultTimeZone = ResolveTimeZone(options.TimeZoneId);
        _selectedTimeZone = _defaultTimeZone;
    }

    public IReadOnlyList<TimeZoneOption> AvailableTimeZones { get; } = TimeZoneInfo.GetSystemTimeZones()
        .OrderBy(zone => zone.BaseUtcOffset)
        .ThenBy(zone => zone.Id)
        .Select(zone => new TimeZoneOption(zone.Id, BuildLabel(zone)))
        .ToList();

    public string TimeZoneId => _selectedTimeZone.Id;

    public string DisplayName =>
        string.IsNullOrWhiteSpace(_selectedTimeZone.StandardName) ? _selectedTimeZone.Id : _selectedTimeZone.StandardName;

    public DateTime LocalNow => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _selectedTimeZone);

    public DateTime TodayLocal => LocalNow.Date;

    public void Reset() => _selectedTimeZone = _defaultTimeZone;

    public void SetTimeZone(string? timeZoneId)
    {
        _selectedTimeZone = ResolveTimeZone(timeZoneId);
    }

    public DateTime ToLocalTime(DateTime value)
    {
        var utcValue = value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

        return TimeZoneInfo.ConvertTimeFromUtc(utcValue, _selectedTimeZone);
    }

    public DateTime? ToLocalTime(DateTime? value) => value.HasValue ? ToLocalTime(value.Value) : null;

    public DateTime ToUtc(DateTime value)
    {
        if (value.Kind == DateTimeKind.Utc)
        {
            return value;
        }

        var localValue = value.Kind == DateTimeKind.Unspecified
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Unspecified);

        return TimeZoneInfo.ConvertTimeToUtc(localValue, _selectedTimeZone);
    }

    public string Format(DateTime? value, string format = "yyyy-MM-dd HH:mm:ss")
        => value.HasValue ? ToLocalTime(value.Value).ToString(format) : "-";

    public string FormatTime(DateTime? value)
        => value.HasValue ? ToLocalTime(value.Value).ToString("HH:mm:ss") : "-";

    private static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Local;
    }

    private static string BuildLabel(TimeZoneInfo zone)
    {
        var offset = zone.BaseUtcOffset;
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var absolute = offset.Duration();
        return $"(UTC{sign}{absolute:hh\\:mm}) {zone.Id}";
    }
}

public sealed record TimeZoneOption(string Id, string Label);
