using Hangfire;
using JobPilot;
using JobPilot.Sample.Hangfire;

var builder = WebApplication.CreateBuilder(args);

// 1. Hangfire, configured the way you normally would. This sample keeps its jobs in memory.
builder.Services.AddHangfire(config => config
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseInMemoryStorage());
builder.Services.AddHangfireServer();

// 2. JobPilot: dashboard + API, its own storage, and the Hangfire provider.
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage(builder.Configuration.GetConnectionString("JobPilot") ?? "Data Source=jobpilot-hangfire.db")
    .AddHangfireProvider();

var app = builder.Build();

var recurring = app.Services.GetRequiredService<IRecurringJobManager>();
recurring.AddOrUpdate<SampleJobs>("cleanup-every-minute", jobs => jobs.CleanupAsync(CancellationToken.None), "* * * * *");
recurring.AddOrUpdate<SampleJobs>("month-end-report", jobs => jobs.BuildReportAsync(CancellationToken.None), "0 18 L * *");

app.UseJobPilot();
app.MapGet("/", () => Results.Redirect("/jobpilot"));
app.Run();
