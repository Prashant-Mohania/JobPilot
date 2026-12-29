# Writing a provider

JobPilot talks to schedulers through `JobPilot.Abstractions`. There are providers for OpenTicker, Quartz.NET and Hangfire. A provider implements a small root interface and whichever feature interfaces its scheduler supports. The dashboard hides everything a provider doesn't support.

```csharp
public interface IJobProvider
{
    ProviderDescriptor Descriptor { get; }   // key, name, version, capabilities, schedule time zone
    Task<ProviderHealth> GetHealthAsync(CancellationToken ct = default);
    TFeature? GetFeature<TFeature>() where TFeature : class;
}
```

| Feature interface | Powers |
|---|---|
| `IFunctionCatalog` | Function lists and pickers. |
| `IOneTimeJobs` | The Jobs page. |
| `IRecurringJobs` | The Recurring page, history and timeline. |
| `IChainJobs` | The Chains page. |
| `IJobStatistics` | The Overview. |
| `IHostController` | The host status and controls in the top bar. |
| `IJobChangeFeed` | Live updates. Without it, pages change only when they are reloaded. |

## Rules for providers

- **Filter in the database** when the scheduler can. Every query carries `AllowedFunctions`, set by JobPilot from the caller's permissions. When it isn't null, return only jobs whose function is in it.
- **Don't check permissions yourself.** JobPilot's `JobService` does that before calling you. Don't call providers from anywhere else.
- **Throw JobPilot exceptions**: `NotFoundException`, `JobPilotValidationException`, `NotSupportedByProviderException`. The API turns them into 404, 400 and 501.
- **Never tie job execution to the caller's `CancellationToken`.** Use it for queries, not for anything that starts work in the background.
- **Put everything a page shows in the `JobChange`.** Open pages update from it and never read the scheduler again, so report the whole job: name, status, times, tries and, for a failure, the message.
- **Raise `IJobChangeFeed.Changed` after the change is stored**, in the order things happened. Reporting the same state twice is fine: JobPilot counts it once. Actions taken in JobPilot are announced for you.
- **Override `CountFailedAsync`** if the scheduler can count failures cheaply. Every page shows that number.

## Names and run history

- **Function names are what permissions are about**, so they must be stable. If the scheduler has no names of its own, use `JobFunctionCatalog`: it finds the classes and methods marked `[JobFunction]` and `[JobGroup]`.
- **If the scheduler keeps no history**, record each run in `IRunHistoryStore` and answer queries from it. JobPilot removes old runs for you.
- **Leave out the capabilities you can't support.** For example, without `PauseRecurring` the dashboard hides pausing and `JobService` refuses it.

## Registering

```csharp
public static JobPilotBuilder AddMySchedulerProvider(this JobPilotBuilder builder)
{
    builder.Services.AddSingleton<IJobProvider, MySchedulerProvider>();
    return builder;
}
```

`src/JobPilot.OpenTicker` implements every feature. `src/JobPilot.Quartz` shows a scheduler without history, and `src/JobPilot.Hangfire` one that can't filter in its storage.
