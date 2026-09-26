using System.Globalization;

namespace JobPilot.Web.Services;

/// <summary>Parses and formats retry waits such as <c>30s, 2m, 1h</c>.</summary>
public static class Durations
{
    public static bool TryParseList(string? text, out List<int> seconds, out string? error)
    {
        seconds = new List<int>();
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        foreach (var raw in text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.Trim().ToLowerInvariant();
            var unit = part[^1];
            var multiplier = unit switch { 's' => 1, 'm' => 60, 'h' => 3600, _ => 0 };
            var number = multiplier == 0 ? part : part[..^1];
            if (!int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 0)
            {
                error = $"'{raw}' isn't a wait. Use values like 30s, 2m or 1h.";
                return false;
            }

            seconds.Add(value * (multiplier == 0 ? 1 : multiplier));
        }

        return true;
    }

    public static string Format(IEnumerable<int>? seconds) =>
        seconds is null ? string.Empty : string.Join(", ", seconds.Select(Format));

    public static string Format(int seconds) =>
        seconds % 3600 == 0 && seconds > 0 ? $"{seconds / 3600}h"
        : seconds % 60 == 0 && seconds > 0 ? $"{seconds / 60}m"
        : $"{seconds}s";
}
