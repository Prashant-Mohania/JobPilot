using JobPilot.Jobs;
using System.Globalization;
using System.Security.Claims;
using JobPilot.Access;
using JobPilot.Options;
using Microsoft.Extensions.Options;

namespace JobPilot.Web.Services;

public enum ToastKind
{
    Success,
    Error,
    Info
}

public sealed record Toast(Guid Id, ToastKind Kind, string Message);

/// <summary>Short confirmation and error messages shown top-right.</summary>
public sealed class ToastService
{
    private readonly List<Toast> _toasts = new();

    public event Action? Changed;

    public IReadOnlyList<Toast> Toasts => _toasts;

    public void Success(string message) => Show(ToastKind.Success, message);
    public void Error(string message) => Show(ToastKind.Error, message);
    public void Info(string message) => Show(ToastKind.Info, message);

    public void Dismiss(Guid id)
    {
        _toasts.RemoveAll(t => t.Id == id);
        Changed?.Invoke();
    }

    private void Show(ToastKind kind, string message)
    {
        var toast = new Toast(Guid.NewGuid(), kind, message);
        _toasts.Add(toast);
        if (_toasts.Count > 4)
        {
            _toasts.RemoveAt(0);
        }

        Changed?.Invoke();
        _ = DismissLaterAsync(toast.Id, kind == ToastKind.Error ? 8000 : 4000);
    }

    private async Task DismissLaterAsync(Guid id, int delay)
    {
        await Task.Delay(delay);
        Dismiss(id);
    }
}

/// <summary>Formats times in the signed-in user's time zone and clock preference.</summary>
public sealed class UserClock
{
    private readonly PreferenceService _preferences;
    private readonly IJobPilotPrincipalAccessor _principal;
    private EffectivePreferences? _current;

    public UserClock(PreferenceService preferences, IJobPilotPrincipalAccessor principal)
    {
        _preferences = preferences;
        _principal = principal;
    }

    public EffectivePreferences Preferences => _current ?? throw new InvalidOperationException("Call EnsureLoadedAsync first.");

    public TimeZoneInfo Zone { get; private set; } = TimeZoneInfo.Utc;

    public async Task<EffectivePreferences> EnsureLoadedAsync()
    {
        if (_current is not null)
        {
            return _current;
        }

        var principal = await _principal.GetPrincipalAsync();
        await ApplyAsync(await _preferences.GetAsync(principal?.FindFirstValue(JobPilotClaims.UserId)));
        return _current!;
    }

    public Task ApplyAsync(EffectivePreferences preferences)
    {
        _current = preferences;
        Zone = PreferenceService.TryFindTimeZone(preferences.TimeZoneId, out var zone) ? zone : TimeZoneInfo.Utc;
        return Task.CompletedTask;
    }

    public DateTimeOffset Now => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone);

    public DateTimeOffset ToLocal(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, Zone);

    private string TimeFormat(bool seconds) => (_current?.Use24HourClock ?? true)
        ? (seconds ? "HH:mm:ss" : "HH:mm")
        : (seconds ? "h:mm:ss tt" : "h:mm tt");

    /// <summary>Time only when today, otherwise date and time.</summary>
    public string Short(DateTimeOffset? value, bool seconds = false)
    {
        if (value is null)
        {
            return "—";
        }

        var local = ToLocal(value.Value);
        return local.Date == Now.Date
            ? local.ToString(TimeFormat(seconds), CultureInfo.InvariantCulture)
            : local.ToString("dd MMM " + TimeFormat(seconds), CultureInfo.InvariantCulture);
    }

    public string Full(DateTimeOffset? value) =>
        value is null ? "—" : ToLocal(value.Value).ToString("dd MMM yyyy " + TimeFormat(true), CultureInfo.InvariantCulture) + " " + ZoneAbbreviation;

    public string Relative(DateTimeOffset? value)
    {
        if (value is null)
        {
            return "—";
        }

        var delta = value.Value - DateTimeOffset.UtcNow;
        var future = delta > TimeSpan.Zero;
        var span = delta.Duration();
        var text = span.TotalSeconds < 45 ? (future ? "in a moment" : "just now")
            : span.TotalMinutes < 60 ? $"{(int)Math.Round(span.TotalMinutes)}m"
            : span.TotalHours < 24 ? $"{(int)span.TotalHours}h {(span.Minutes > 0 ? span.Minutes + "m" : string.Empty)}".Trim()
            : $"{(int)span.TotalDays}d";
        return span.TotalSeconds < 45 ? text : future ? "in " + text : text + " ago";
    }

    /// <summary>How long a run took, or how long it has been running so far.</summary>
    public static string Duration(JobStatus status, DateTimeOffset? startedAt, TimeSpan? duration)
    {
        if (status != JobStatus.Running || startedAt is not { } started)
        {
            return Duration(duration);
        }

        var soFar = DateTimeOffset.UtcNow - started;
        return Duration(soFar < TimeSpan.Zero ? TimeSpan.Zero : soFar);
    }

    public static string Duration(TimeSpan? value)
    {
        if (value is null)
        {
            return "—";
        }

        var d = value.Value;
        return d.TotalSeconds < 1 ? $"{d.TotalMilliseconds:0}ms"
            : d.TotalSeconds < 60 ? $"{d.TotalSeconds:0.0}s"
            : d.TotalMinutes < 60 ? $"{(int)d.TotalMinutes}m {d.Seconds:00}s"
            : $"{(int)d.TotalHours}h {d.Minutes:00}m";
    }

    public string ZoneAbbreviation => Abbreviate(Zone);

    public string ZoneLabel => $"{ZoneAbbreviation} · UTC{FormatOffset(Zone.GetUtcOffset(DateTime.UtcNow))}";

    public static string FormatOffset(TimeSpan offset) => (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString(@"hh\:mm");

    public static string Abbreviate(TimeZoneInfo zone)
    {
        if (zone.Id is "UTC" or "Etc/UTC") return "UTC";
        var name = zone.IsDaylightSavingTime(DateTime.UtcNow) ? zone.DaylightName : zone.StandardName;
        var letters = new string(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetter(w[0])).Select(w => char.ToUpperInvariant(w[0])).ToArray());
        return letters.Length is >= 2 and <= 5 ? letters : zone.Id;
    }
}

/// <summary>Resolves the <c>data-mode</c>/<c>data-scheme</c> attributes and the Company scheme's colours.</summary>
public sealed class ThemeService
{
    private readonly IOptionsMonitor<JobPilotOptions> _options;

    public ThemeService(IOptionsMonitor<JobPilotOptions> options)
    {
        _options = options;
    }

    /// <summary>Inline CSS variables for the Company scheme, or null when no brand colour is configured.</summary>
    public string? CompanyStyle()
    {
        var hex = _options.CurrentValue.Appearance.BrandColor;
        if (!TryParse(hex, out var rgb))
        {
            return null;
        }

        var on = ContrastRatio(rgb, (255, 255, 255)) >= 4.5 ? "#FFFFFF" : "#141413";
        var darkText = Adjust(rgb, (21, 24, 32), towards: (255, 255, 255));
        var lightText = Adjust(rgb, (255, 255, 255), towards: (0, 0, 0));
        return $"--jp-brand:{Hex(rgb)};--jp-brand-on:{on};--jp-brand-rgb:{rgb.R},{rgb.G},{rgb.B};" +
               $"--jp-brand-text-dark:{Hex(darkText)};--jp-brand-text-light:{Hex(lightText)};";
    }

    /// <summary>Moves a colour towards white or black until its text has 4.5:1 contrast on the background.</summary>
    internal static (int R, int G, int B) Adjust((int R, int G, int B) color, (int R, int G, int B) background, (int R, int G, int B) towards)
    {
        var current = color;
        for (var i = 0; i < 20 && ContrastRatio(current, background) < 4.5; i++)
        {
            current = ((current.R * 4 + towards.R) / 5, (current.G * 4 + towards.G) / 5, (current.B * 4 + towards.B) / 5);
        }

        return current;
    }

    public static bool TryParse(string? hex, out (int R, int G, int B) rgb)
    {
        rgb = default;
        if (hex is not { Length: 7 } || hex[0] != '#' || !int.TryParse(hex[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        rgb = ((value >> 16) & 0xFF, (value >> 8) & 0xFF, value & 0xFF);
        return true;
    }

    public static double ContrastRatio((int R, int G, int B) a, (int R, int G, int B) b)
    {
        var la = Luminance(a) + 0.05;
        var lb = Luminance(b) + 0.05;
        return la > lb ? la / lb : lb / la;
    }

    private static double Luminance((int R, int G, int B) c)
    {
        static double Channel(int v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    private static string Hex((int R, int G, int B) c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
