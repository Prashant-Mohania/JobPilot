using JobPilot;
using JobPilot.Sample.Quartz;
using Quartz;

var builder = WebApplication.CreateBuilder(args);

// 1. Quartz.NET, configured the way you normally would. This sample keeps its schedule in memory.
builder.Services.AddQuartz(q =>
{
    q.ScheduleJob<CleanupJob>(t => t.WithIdentity("cleanup").WithDescription("Every minute").WithCronSchedule("0 * * * * ?"));
    q.ScheduleJob<ReportJob>(t => t.WithIdentity("month-end").WithDescription("Last day of the month").WithCronSchedule("0 0 18 L * ?"));
});
builder.Services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);

// 2. JobPilot: dashboard + API, its own storage (users, roles and the run history), and the Quartz provider.
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage(builder.Configuration.GetConnectionString("JobPilot") ?? "Data Source=jobpilot-quartz.db")
    .AddQuartzProvider();

var app = builder.Build();
app.UseJobPilot();
app.MapGet("/", () => Results.Redirect("/jobpilot"));
app.Run();

/// <summary>Exposed for integration tests (WebApplicationFactory).</summary>
public partial class Program;
