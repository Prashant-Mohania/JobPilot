using System.Security.Claims;
using JobPilot.Options;
using Microsoft.Extensions.Options;

namespace JobPilot.Access;

/// <summary>Supplies the current caller's principal (HttpContext for requests, the circuit's auth state in Blazor).</summary>
public interface IJobPilotPrincipalAccessor
{
    Task<ClaimsPrincipal?> GetPrincipalAsync();
}

public static class ThemeSchemes
{
    public static readonly IReadOnlyList<string> Modes = new[] { "light", "dark", "system" };
    public static readonly IReadOnlyList<string> BuiltIn = new[] { "amber", "ocean", "teal", "violet", "magenta", "graphite" };
    public const string Company = "company";
}

/// <summary>Effective per-user settings, with defaults from options filled in.</summary>
public sealed record EffectivePreferences(string Mode, string Scheme, string TimeZoneId, bool Use24HourClock, int PageSize, bool LiveUpdates);

public sealed class PreferenceService
{
    private readonly IUserPreferenceStore _store;
    private readonly IOptionsMonitor<JobPilotOptions> _options;

    public PreferenceService(IUserPreferenceStore store, IOptionsMonitor<JobPilotOptions> options)
    {
        _store = store;
        _options = options;
    }

    public IReadOnlyList<string> AvailableSchemes =>
        HasCompanyScheme ? ThemeSchemes.BuiltIn.Append(ThemeSchemes.Company).ToList() : ThemeSchemes.BuiltIn;

    public bool HasCompanyScheme => !string.IsNullOrWhiteSpace(_options.CurrentValue.Appearance.BrandColor);

    public async Task<EffectivePreferences> GetAsync(string? userId, CancellationToken cancellationToken = default)
    {
        var stored = string.IsNullOrEmpty(userId) ? null : await _store.FindAsync(userId, cancellationToken);
        return Resolve(stored);
    }

    public async Task SaveAsync(string userId, EffectivePreferences preferences, CancellationToken cancellationToken = default)
    {
        if (!ThemeSchemes.Modes.Contains(preferences.Mode))
        {
            throw new JobPilotValidationException("Unknown mode.");
        }

        if (!AvailableSchemes.Contains(preferences.Scheme))
        {
            throw new JobPilotValidationException("Unknown colour scheme.");
        }

        if (!TryFindTimeZone(preferences.TimeZoneId, out _))
        {
            throw new JobPilotValidationException("Unknown time zone.");
        }

        await _store.SaveAsync(new UserPreference
        {
            UserId = userId,
            Mode = preferences.Mode,
            Scheme = preferences.Scheme,
            TimeZoneId = preferences.TimeZoneId,
            Use24HourClock = preferences.Use24HourClock,
            PageSize = Math.Clamp(preferences.PageSize, 10, 100),
            LiveUpdates = preferences.LiveUpdates
        }, cancellationToken);
    }

    public EffectivePreferences Resolve(UserPreference? stored)
    {
        var options = _options.CurrentValue;
        var mode = stored?.Mode ?? options.Appearance.DefaultMode;
        if (!ThemeSchemes.Modes.Contains(mode)) mode = "dark";

        var scheme = stored?.Scheme ?? options.Appearance.DefaultScheme;
        if (!AvailableSchemes.Contains(scheme)) scheme = "amber";

        var timeZone = stored?.TimeZoneId ?? options.TimeZoneId ?? TimeZoneInfo.Local.Id;
        if (!TryFindTimeZone(timeZone, out _)) timeZone = TimeZoneInfo.Utc.Id;

        return new EffectivePreferences(mode, scheme, timeZone, stored?.Use24HourClock ?? true, stored?.PageSize ?? 25, stored?.LiveUpdates ?? true);
    }

    public static bool TryFindTimeZone(string? id, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Utc;
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return false;
        }
    }
}
