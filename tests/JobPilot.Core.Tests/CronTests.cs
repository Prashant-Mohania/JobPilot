using JobPilot.Jobs;

namespace JobPilot.Core.Tests;

public sealed class CronTests
{
    [Theory]
    [InlineData("0 */5 * * * *", true)]
    [InlineData("0  0 2 * * *", true)]
    [InlineData("*/5 * * * *", false)] // 5 fields: OpenTicker needs seconds first
    [InlineData("not a cron", false)]
    [InlineData("", false)]
    public void Validates_six_field_expressions(string expression, bool valid) =>
        Assert.Equal(valid, Cron.TryParse(expression, out _));

    [Fact]
    public void Next_runs_are_evaluated_in_the_schedule_zone_and_returned_in_utc()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus-5-30", TimeSpan.FromMinutes(330), "IST", "IST");
        var after = new DateTimeOffset(2026, 9, 26, 0, 0, 0, TimeSpan.Zero); // 05:30 local

        var next = Cron.Next("0 0 6 * * *", after, zone, 2);

        Assert.Equal(new DateTimeOffset(2026, 9, 26, 0, 30, 0, TimeSpan.Zero), next[0]);
        Assert.Equal(new DateTimeOffset(2026, 9, 27, 0, 30, 0, TimeSpan.Zero), next[1]);
    }

    [Fact]
    public void Describes_schedules_in_plain_english() =>
        Assert.Contains("5 minutes", Cron.Describe("0 */5 * * * *"));
}
