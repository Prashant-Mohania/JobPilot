using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CronExpressionDescriptor;
using JobPilot.Jobs;

namespace JobPilot.Quartz;

/// <summary>
/// Translates between JobPilot's cron (6 fields, weekdays 0-6 from Sunday) and Quartz's (weekdays 1-7 from Sunday, "?" for
/// "no specific day", optional year, and L, W and #, which JobPilot's format doesn't have).
/// </summary>
internal static class QuartzCron
{
    private static readonly string[] Days = { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" };

    public static string ToQuartz(string cron)
    {
        var f = Cron.Normalize(cron).Split(' ');
        var (dayOfMonth, weekday) = (f[3], f[5]);
        if (dayOfMonth != "*" && weekday != "*")
        {
            throw new JobPilotValidationException("Quartz.NET can't combine a day of the month with a weekday. Set one of them to *.");
        }

        if (weekday == "*")
        {
            weekday = "?";
        }
        else
        {
            dayOfMonth = "?";
            weekday = string.Join(',', ParseWeekdays(weekday, firstDay: 0)!.Select(d => Days[d]));
        }

        return string.Join(' ', f[0], f[1], f[2], dayOfMonth, f[4], weekday);
    }

    /// <summary>False when the Quartz expression uses something JobPilot's cron can't express.</summary>
    public static bool TryFromQuartz(string quartz, [NotNullWhen(true)] out string? cron)
    {
        cron = null;
        var f = quartz.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (f.Length is < 6 or > 7 || (f.Length == 7 && f[6] != "*"))
        {
            return false;
        }

        var weekday = "*";
        if (f[5] is not ("?" or "*"))
        {
            if (ParseWeekdays(f[5], firstDay: 1) is not { } days)
            {
                return false;
            }

            weekday = string.Join(',', days);
        }

        var candidate = string.Join(' ', f[0], f[1], f[2], f[3] == "?" ? "*" : f[3], f[4], weekday);
        if (!Cron.TryParse(candidate, out _))
        {
            return false;
        }

        cron = candidate;
        return true;
    }

    public static string Describe(string quartz)
    {
        try
        {
            return ExpressionDescriptor.GetDescription(quartz, new CronExpressionDescriptor.Options
            {
                Use24HourTimeFormat = true,
                DayOfWeekStartIndexZero = false,
                ThrowExceptionOnParseError = false
            });
        }
        catch (FormatException)
        {
            return quartz;
        }
    }

    /// <summary>Expands a weekday field into days from 0 (Sunday) to 6, or null if it isn't a plain list, range or step.</summary>
    private static List<int>? ParseWeekdays(string field, int firstDay)
    {
        var result = new SortedSet<int>();
        foreach (var part in field.Split(','))
        {
            var pieces = part.Split('/');
            var step = 1;
            if (pieces.Length > 2 || (pieces.Length == 2 && (!int.TryParse(pieces[1], NumberStyles.None, CultureInfo.InvariantCulture, out step) || step < 1)))
            {
                return null;
            }

            int from, to;
            var range = pieces[0].Split('-');
            if (range is ["*"])
            {
                (from, to) = (0, 6);
            }
            else if (range.Length == 1 && ParseDay(range[0], firstDay) is { } day)
            {
                (from, to) = (day, pieces.Length == 2 ? 6 : day);
            }
            else if (range.Length == 2 && ParseDay(range[0], firstDay) is { } first && ParseDay(range[1], firstDay) is { } last)
            {
                (from, to) = (first, last < first ? last + 7 : last); // FRI-MON wraps around the week
            }
            else
            {
                return null;
            }

            for (var d = from; d <= to; d += step)
            {
                result.Add(d % 7);
            }
        }

        return result.ToList();
    }

    private static int? ParseDay(string text, int firstDay)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return number >= firstDay && number <= firstDay + 6 ? number - firstDay : null;
        }

        // NCrontab also accepts full names such as Monday.
        var index = Array.FindIndex(Days, d => text.Length >= 3 && text.StartsWith(d, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? null : index;
    }
}
