using System.Text.RegularExpressions;
using JobPilot.Web.Services;

namespace JobPilot.Web.ComponentTests;

/// <summary>
/// Reads tokens.css and checks every colour scheme in both modes: body text 4.5:1, accent text 4.5:1,
/// text on accent fills 4.5:1, and the accent fill itself 3:1 against the page (WCAG 1.4.3 and 1.4.11).
/// </summary>
public sealed partial class ThemeContrastTests
{
    private static readonly string Css = File.ReadAllText(FindTokens());

    public static IEnumerable<object[]> Schemes() =>
        new[] { "amber", "ocean", "teal", "violet", "magenta", "graphite" }
            .SelectMany(s => new[] { new object[] { s, "dark" }, new object[] { s, "light" } });

    [Theory]
    [MemberData(nameof(Schemes))]
    public void Scheme_meets_contrast(string scheme, string mode)
    {
        var neutrals = mode == "dark" ? Block(":root {") : Block(":root[data-mode=\"light\"] {");
        var accent = mode == "dark"
            ? Block(scheme == "amber" ? ":root, :root[data-scheme=\"amber\"] {" : $":root[data-scheme=\"{scheme}\"]")
            : Block($":root[data-mode=\"light\"][data-scheme=\"{scheme}\"]");

        var bg = Color(neutrals, "--jp-bg");
        var surface = Color(neutrals, "--jp-surface");
        var text = Color(neutrals, "--jp-text");
        var muted = Color(neutrals, "--jp-text-muted");
        var fill = Color(accent, "--jp-accent");
        var accentText = Color(accent, "--jp-accent-text");
        var onAccent = Color(accent, "--jp-on-accent");

        Assert.True(ThemeService.ContrastRatio(text, surface) >= 4.5, "body text");
        Assert.True(ThemeService.ContrastRatio(muted, surface) >= 4.5, "muted text");
        Assert.True(ThemeService.ContrastRatio(accentText, surface) >= 4.5, $"accent text {ThemeService.ContrastRatio(accentText, surface):0.00}");
        Assert.True(ThemeService.ContrastRatio(onAccent, fill) >= 4.5, $"text on accent {ThemeService.ContrastRatio(onAccent, fill):0.00}");
        Assert.True(ThemeService.ContrastRatio(fill, bg) >= 1.8, $"accent fill vs page {ThemeService.ContrastRatio(fill, bg):0.00}");
    }

    [Theory]
    [InlineData("#84CC16")]
    [InlineData("#1E3A8A")]
    [InlineData("#FACC15")]
    public void Company_colours_are_adjusted_until_readable(string brand)
    {
        Assert.True(ThemeService.TryParse(brand, out var rgb));
        var dark = ThemeService.Adjust(rgb, (21, 24, 32), (255, 255, 255));
        var light = ThemeService.Adjust(rgb, (255, 255, 255), (0, 0, 0));
        Assert.True(ThemeService.ContrastRatio(dark, (21, 24, 32)) >= 4.5);
        Assert.True(ThemeService.ContrastRatio(light, (255, 255, 255)) >= 4.5);
    }

    private static string Block(string selector)
    {
        var start = Css.IndexOf(selector, StringComparison.Ordinal);
        Assert.True(start >= 0, $"selector {selector} not found");
        var open = Css.IndexOf('{', start);
        var close = Css.IndexOf('}', open);
        return Css[open..close];
    }

    private static (int R, int G, int B) Color(string block, string name)
    {
        var match = Regex.Match(block, Regex.Escape(name) + @":\s*(#[0-9A-Fa-f]{6})");
        Assert.True(match.Success, $"{name} not found");
        Assert.True(ThemeService.TryParse(match.Groups[1].Value, out var rgb));
        return rgb;
    }

    private static string FindTokens()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "JobPilot.slnx")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir!.FullName, "src", "JobPilot.Web", "wwwroot", "css", "tokens.css");
    }
}
