# Quartz.NET

Configure Quartz.NET as you normally would, then add the provider. It works with Quartz 3.x on .NET 8, 9 and 10, and with any Quartz job store.

```bash
dotnet add package Quartz.Extensions.Hosting --version "3.*"
dotnet add package JobPilot.Web --prerelease
dotnet add package JobPilot.Quartz --prerelease
dotnet add package JobPilot.Storage.Sqlite --prerelease
```

JobPilot's packages aren't on NuGet yet, so [build them first](./getting-started#_1-install-the-packages).

```csharp
builder.Services.AddQuartz(q =>
    q.ScheduleJob<CleanupJob>(t => t.WithIdentity("cleanup").WithCronSchedule("0 0 * * * ?")));
builder.Services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);

builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage("Data Source=jobpilot.db")
    .AddQuartzProvider();

var app = builder.Build();
app.UseJobPilot();
```

On .NET 10, also add the project setting from [Getting started](./getting-started#net-10-include-blazor-s-script).

| Option | Default | What it does |
|---|---|---|
| `SchedulerName` | the default scheduler | Which scheduler to manage, if the app runs more than one. |
| `ScheduleTimeZone` | UTC | Time zone for schedules created in the dashboard. Schedules defined in code keep their own. |

## Name your jobs

`[JobFunction]` gives a job class the name that people see and that permissions use. Quartz fills the job's properties from its arguments.

```csharp
[JobGroup("grp_finance", "Finance")]
[JobFunction("Payment.Process", ExampleArguments = """{"orderId":"A-1001"}""")]
public sealed class PaymentJob : IJob
{
    public string? OrderId { get; set; }

    public Task Execute(IJobExecutionContext context) => ProcessAsync(OrderId, context.CancellationToken);
}
```

## What maps to what

| JobPilot | Quartz.NET |
|---|---|
| Function | A job class |
| One-time job | A trigger that fires once |
| Recurring job | A trigger that repeats |
| Pause / resume | Pause or resume that trigger |
| Stop | Interrupt, which cancels `context.CancellationToken` |
| Host start / stop | Start and standby |
| Run history | JobPilot's own storage |

## Things to know

- **Quartz keeps no run history, so JobPilot records it** from the moment you add the provider. It keeps 30 days by default; see `Storage.KeepRunHistoryDays` in [Configuration](./configuration).
- **Quartz has no chains and no retries per job**, so the dashboard hides both. You can still retry a failed job by hand.
- **Schedules in the dashboard use 6 fields with seconds first**, for example `0 */5 * * * *`. Quartz's own expressions, such as `0 0 18 L * ?`, are shown and described as they are.
- **Schedules defined in code come back when the app starts.** Change those in code, not in the dashboard.
- **Stop works on the node that runs the job**, and only if the job watches `context.CancellationToken`.
- **If the app crashes, its running jobs can keep showing as Running** in a cluster with automatic instance IDs, until the history is cleaned up.
- **`[DisallowConcurrentExecution]` covers runs started from the dashboard and runs from your code separately**, because JobPilot adds its own Quartz job for each function.
