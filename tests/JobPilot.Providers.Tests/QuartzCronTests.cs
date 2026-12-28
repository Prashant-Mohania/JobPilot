using JobPilot.Jobs;
using JobPilot.Quartz;
using Quartz;

namespace JobPilot.Providers.Tests;

public sealed class QuartzCronTests
{
    [Theory]
    [InlineData("0 */5 * * * *")]
    [InlineData("30 15 9 * * *")]
    [InlineData("0 0 9 * * 1-5")]
    [InlineData("0 0 9 * * 0")]
    [InlineData("0 0 9 * * 6")]
    [InlineData("0 0 9 * * MON,WED,FRI")]
    [InlineData("0 0 9 * * */2")]
    [InlineData("0 0 0 1 * *")]
    [InlineData("0 0 0 1,15 */3 *")]
    [InlineData("0 10-50/20 8-18 * JAN-JUN *")]
    public void Runs_at_the_same_times_in_Quartz_as_JobPilot_shows(string cron)
    {
        var start = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var expected = Cron.Next(cron, start, TimeZoneInfo.Utc, 40);

        var quartz = new CronExpression(QuartzCron.ToQuartz(cron)) { TimeZone = TimeZoneInfo.Utc };
        var actual = new List<DateTimeOffset>();
        for (var at = quartz.GetNextValidTimeAfter(start); actual.Count < 40 && at is not null; at = quartz.GetNextValidTimeAfter(at.Value))
        {
            actual.Add(at.Value);
        }

        Assert.Equal(expected, actual);

        // And back again, to what the edit form shows.
        Assert.True(QuartzCron.TryFromQuartz(QuartzCron.ToQuartz(cron), out var shown));
        Assert.Equal(expected, Cron.Next(shown, start, TimeZoneInfo.Utc, 40));
    }

    [Theory]
    [InlineData("0 0 12 ? * 2-6", "0 0 12 * * 1,2,3,4,5")]
    [InlineData("0 0 12 ? * FRI-MON", "0 0 12 * * 0,1,5,6")]
    [InlineData("0 0 12 * * ? *", "0 0 12 * * *")]
    public void Reads_Quartz_weekdays_which_start_at_1_on_Sunday(string quartz, string expected)
    {
        Assert.True(QuartzCron.TryFromQuartz(quartz, out var cron));
        Assert.Equal(expected, cron);
    }

    [Theory]
    [InlineData("0 0 12 L * ?")]
    [InlineData("0 0 12 15W * ?")]
    [InlineData("0 0 12 ? * 6L")]
    [InlineData("0 0 12 ? * 2#1")]
    [InlineData("0 0 12 1 1 ? 2030")]
    public void Says_so_when_JobPilots_format_cannot_express_it(string quartz)
    {
        Assert.False(QuartzCron.TryFromQuartz(quartz, out _));
        Assert.NotEmpty(QuartzCron.Describe(quartz));
    }

    [Fact]
    public void Day_of_month_together_with_weekday_is_refused()
    {
        Assert.Throws<JobPilotValidationException>(() => QuartzCron.ToQuartz("0 0 12 13 * 5"));
    }
}
