namespace JobPilot.Web.Components.Pages;

/// <summary>The starter code the first-run page shows for each scheduler.</summary>
internal static class FirstRunSamples
{
    public static (string Hint, string Code) For(string providerKey) => providerKey switch
    {
        "quartz" => ("Mark an IJob class with [JobFunction].", QuartzCode),
        "hangfire" => ("Mark a public method with [JobFunction].", HangfireCode),
        _ => ("Mark a method with [TickerFunction].", OpenTickerCode)
    };

    private const string OpenTickerCode = """
        public class ReportJobs
        {
            [JobGroup("grp_reports", "Reporting")]
            [TickerFunction("Reports.Daily")]
            public Task DailyAsync(TickerFunctionContext ctx, CancellationToken ct)
            {
                // your work here
                return Task.CompletedTask;
            }
        }
        """;

    private const string QuartzCode = """
        [JobGroup("grp_reports", "Reporting")]
        [JobFunction("Reports.Daily")]
        public class DailyReportJob : IJob
        {
            public Task Execute(IJobExecutionContext context)
            {
                // your work here
                return Task.CompletedTask;
            }
        }
        """;

    private const string HangfireCode = """
        public class ReportJobs
        {
            [JobGroup("grp_reports", "Reporting")]
            [JobFunction("Reports.Daily")]
            public Task DailyAsync(CancellationToken ct)
            {
                // your work here
                return Task.CompletedTask;
            }
        }
        """;
}
