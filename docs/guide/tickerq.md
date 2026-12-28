# TickerQ

`JobPilot.TickerQ` manages TickerQ through TickerQ's own persistence provider and managers. You configure TickerQ exactly as you would without JobPilot; then add the provider:

```csharp
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage("Data Source=jobpilot.db")
    .AddTickerQProvider();                            // default entities
    // .AddTickerQProvider<MyTimeTicker, MyCronTicker>(); // custom entity types
```

## Versions

TickerQ ships one line per .NET version. JobPilot supports **8.3 on .NET 8, 9.3 on .NET 9 and 10.4 on .NET 10**.

TickerQ changed its license in 8.5, 9.5 and 10.5: from those versions on it is source-available, not open source. JobPilot stays on the last versions released under MIT or Apache-2.0, and its package refuses newer ones.

Queries, filtering, paging and counts run in the database through TickerQ's `ITickerQueryable`.

TickerQ 10.4 added a second pause flag, `IsSystemPaused`, which TickerQ can set itself. JobPilot shows those schedules as **Paused by the system**. The column is new in 10.4, so add a TickerQ migration when you upgrade.

## What maps to what

| JobPilot | TickerQ |
|---|---|
| One-time job | Time ticker |
| Recurring job | Cron ticker |
| Recurring job run | Cron ticker occurrence |
| Chain | Time ticker with children |
| Pause / resume | `CronTickerEntity.IsEnabled` (planned but unstarted runs are removed when paused) |
| Run now (recurring) | An on-demand occurrence, dispatched immediately |
| Stop | `TickerCancellationTokenManager` |
| Host start / stop | `ITickerQHostScheduler` |

Statuses are normalised: TickerQ's `Idle` shows as **Scheduled**, `InProgress` as **Running**, `Done` and `DueDone` (ran late) as **Succeeded**.

## Things to know

- **Schedules use 6 fields with seconds first**: `sec min hour day month weekday`, for example `0 */5 * * * *`. They're evaluated in the scheduler's time zone (`ConfigureScheduler(o => o.SchedulerTimeZone = …)`), shown on the Recurring page.
- **Priority and concurrency are set per function in code** (`[TickerFunction("Name", TickerTaskPriority.High, maxConcurrency: 2)]`). The dashboard shows them read-only.
- **Chains have at most 3 steps.** TickerQ runs a job, its children and their children.
- **Stop works on the node running the job.** In a multi-node setup, stopping from another node reports that it couldn't be stopped.
- **Retries**: TickerQ keeps the last error and the attempt count, not a separate record per attempt.
- **Arguments** are stored as JSON. Enable `ConfigureRequestJsonOptions(o => o.PropertyNameCaseInsensitive = true)` so camelCase JSON fills PascalCase request records.
