using Bunit;
using JobPilot.Jobs;
using JobPilot.Web.Components.Kit;
using JobPilot.Web.Services;
using Microsoft.AspNetCore.Components;

namespace JobPilot.Web.ComponentTests;

public sealed class KitTests : BunitContext
{
    [Theory]
    [InlineData(JobStatus.Failed, "jp-badge--failed", "Failed")]
    [InlineData(JobStatus.Succeeded, "jp-badge--succeeded", "Succeeded")]
    [InlineData(JobStatus.Running, "jp-badge--running", "Running")]
    public void Badge_shows_the_status(JobStatus status, string css, string text)
    {
        var badge = Render<JpBadge>(p => p.Add(b => b.Status, status));
        Assert.Contains(css, badge.Find("span").ClassName);
        Assert.Equal(text, badge.Find("span").TextContent);
    }

    [Fact]
    public void Badge_shows_paused_instead_of_a_status()
    {
        var badge = Render<JpBadge>(p => p.Add(b => b.Status, JobStatus.Succeeded).Add(b => b.Paused, true));
        Assert.Equal("Paused", badge.Find("span").TextContent);
    }

    [Fact]
    public void Run_strip_pads_to_ten_and_labels_failures()
    {
        var runs = Render<JpRuns>(p => p.Add(r => r.Statuses, new[] { JobStatus.Succeeded, JobStatus.Failed, JobStatus.Succeeded }));
        Assert.Equal(10, runs.FindAll("span").Count);
        Assert.Equal("Last 3 runs: 1 failed", runs.Find("div").GetAttribute("aria-label"));
    }

    [Fact]
    public void Switch_reports_its_state_and_toggles()
    {
        var value = false;
        var toggle = Render<JpSwitch>(p => p.Add(s => s.Checked, false).Add(s => s.CheckedChanged, v => value = v).Add(s => s.Label, "Pause Heartbeat"));
        var button = toggle.Find("button");
        Assert.Equal("switch", button.GetAttribute("role"));
        Assert.Equal("false", button.GetAttribute("aria-checked"));

        button.Click();
        Assert.True(value);
    }

    [Fact]
    public void Pager_shows_range_and_disables_edges()
    {
        var pager = Render<JpPager>(p => p.Add(x => x.Page, 1).Add(x => x.PageSize, 25).Add(x => x.TotalCount, 60));
        Assert.Contains("1–25 of 60", pager.Markup);
        Assert.True(pager.Find("button[aria-label='Previous page']").HasAttribute("disabled"));
        Assert.False(pager.Find("button[aria-label='Next page']").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("{ \"a\": 1 }", true)]
    [InlineData("{ a: 1 }", false)]
    public void Json_field_validates(string? json, bool valid) =>
        Assert.Equal(valid, JpJsonField.Validate(json) is null);

    [Fact]
    public void Confirm_dialog_is_an_alertdialog_with_both_buttons()
    {
        var confirmed = false;
        var dialog = Render<JpConfirm>(p => p.Add(c => c.Open, true).Add(c => c.Title, "Delete 2 jobs?")
            .Add(c => c.ConfirmText, "Delete 2 jobs").Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => confirmed = true)));
        JSInterop.Mode = JSRuntimeMode.Loose;

        Assert.NotNull(dialog.Find("[role='alertdialog']"));
        dialog.FindAll("button").Single(b => b.TextContent == "Delete 2 jobs").Click();
        Assert.True(confirmed);
    }

    public KitTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }
}

public sealed class DurationTests
{
    [Theory]
    [InlineData("30s, 2m, 1h", new[] { 30, 120, 3600 })]
    [InlineData("5 15", new[] { 5, 15 })]
    [InlineData("", new int[0])]
    public void Parses_retry_waits(string text, int[] expected)
    {
        Assert.True(Durations.TryParseList(text, out var seconds, out _));
        Assert.Equal(expected, seconds);
    }

    [Fact]
    public void Rejects_nonsense() => Assert.False(Durations.TryParseList("soon", out _, out _));

    [Fact]
    public void Formats_back() => Assert.Equal("30s, 2m, 1h", Durations.Format(new[] { 30, 120, 3600 }));
}
