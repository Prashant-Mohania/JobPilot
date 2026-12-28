# OpenTicker

[OpenTicker](https://github.com/Prashant-Mohania/OpenTicker) is the open source continuation of TickerQ, forked from its last MIT and Apache-2.0 release line. It works on .NET 8, 9 and 10.

`JobPilot.OpenTicker` manages OpenTicker through OpenTicker's own persistence provider and managers. You configure OpenTicker exactly as you would without JobPilot; then add the provider:

```csharp
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage("Data Source=jobpilot.db")
    .AddOpenTickerProvider();                            // default entities
    // .AddOpenTickerProvider<MyTimeTicker, MyCronTicker>(); // custom entity types
```

Queries, filtering, paging and counts run in the database through OpenTicker's `ITickerQueryable`.

OpenTicker can also pause a schedule itself (`IsSystemPaused`). JobPilot shows those as **Paused by the system**.

## Coming from TickerQ

JobPilot no longer has a TickerQ provider, because TickerQ is commercial from versions 8.5, 9.5 and 10.5 on. In your code, replace the TickerQ packages, namespaces and `AddTickerQ` / `UseTickerQ` with their OpenTicker names, and `AddTickerQProvider` with `AddOpenTickerProvider`. Job attributes such as `[TickerFunction]` stay the same.

## What maps to what

| JobPilot | OpenTicker |
|---|---|
| One-time job | Time ticker |
| Recurring job | Cron ticker |
| Recurring job run | Cron ticker occurrence |
| Chain | Time ticker with children |
| Pause / resume | `CronTickerEntity.IsEnabled` (planned but unstarted runs are removed when paused) |
| Run now (recurring) | An on-demand occurrence, dispatched immediately |
| Stop | `TickerCancellationTokenManager` |
| Host start / stop | `IOpenTickerHostScheduler` |

Statuses are normalised: OpenTicker's `Idle` shows as **Scheduled**, `InProgress` as **Running**, `Done` and `DueDone` (ran late) as **Succeeded**.

## Things to know

- **Schedules use 6 fields with seconds first**: `sec min hour day month weekday`, for example `0 */5 * * * *`. They're evaluated in the scheduler's time zone (`ConfigureScheduler(o => o.SchedulerTimeZone = …)`), shown on the Recurring page.
- **Priority and concurrency are set per function in code** (`[TickerFunction("Name", TickerTaskPriority.High, maxConcurrency: 2)]`). The dashboard shows them read-only.
- **Chains have at most 3 steps.** OpenTicker runs a job, its children and their children.
- **Stop works on the node running the job.** In a multi-node setup, stopping from another node reports that it couldn't be stopped.
- **Retries**: OpenTicker keeps the last error and the attempt count, not a separate record per attempt.
- **Arguments** are stored as JSON. Enable `ConfigureRequestJsonOptions(o => o.PropertyNameCaseInsensitive = true)` so camelCase JSON fills PascalCase request records.
