# Hangfire

Configure Hangfire as you normally would, then add the provider. It works with Hangfire 1.8 on .NET 8, 9 and 10, and reads jobs through Hangfire's own storage API.

```bash
dotnet add package Hangfire.NetCore
dotnet add package JobPilot.Web --prerelease
dotnet add package JobPilot.Hangfire --prerelease
dotnet add package JobPilot.Storage.Sqlite --prerelease
```

JobPilot's packages aren't on NuGet yet, so [build them first](./getting-started#_1-install-the-packages).

```csharp
builder.Services.AddHangfire(config => config
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseSqlServerStorage(connectionString));      // from Hangfire.SqlServer, or any other Hangfire storage
builder.Services.AddHangfireServer();

builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage("Data Source=jobpilot.db")
    .AddHangfireProvider();

var app = builder.Build();
app.UseJobPilot();
```

On .NET 10, also add the project setting from [Getting started](./getting-started#net-10-include-blazor-s-script).

| Option | Default | What it does |
|---|---|---|
| `ScheduleTimeZone` | UTC | Time zone for schedules created in the dashboard. Schedules defined in code keep their own. |
| `MaxJobsPerState` | 1000 | How many of the newest jobs in each state are read for lists, filters and counts. |

## Name your jobs

`[JobFunction]` gives a method the name that people see and that permissions use. Arguments are matched to its parameters by name.

```csharp
public sealed class PaymentJobs
{
    [JobGroup("grp_finance", "Finance")]
    [JobFunction("Payment.Process")]
    [AutomaticRetry(Attempts = 2)]
    public Task ProcessAsync(string orderId, decimal amount, CancellationToken cancellationToken) => …;
}
```

## What maps to what

| JobPilot | Hangfire |
|---|---|
| Function | A job method |
| One-time job | A background job |
| Recurring job | A recurring job; its ID is shown as the description |
| Stop / delete | Move the job to the Deleted state, which cancels its `CancellationToken` |
| Retries | `[AutomaticRetry]` on the method |

## Things to know

- **Hangfire can't pause a recurring job or its servers**, so the dashboard hides pausing and host controls. It has no chains that JobPilot can edit.
- **Lists and counts look at the newest 1,000 jobs in each state.** Hangfire can't filter in its storage, so raise `MaxJobsPerState` to look further back, at the cost of slower pages.
- **Hangfire removes finished jobs after about a day** unless you change its expiration, so the 7 and 14 day views show only what it still has.
- **Deleted jobs show as Cancelled** until Hangfire removes them.
- **Only the run time of a scheduled job can be changed.** Delete it and create a new one to change the rest.
- **The Jobs page also lists the runs of recurring jobs**, because Hangfire stores both the same way.
