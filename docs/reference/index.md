# Writing a provider

JobPilot talks to schedulers through `JobPilot.Abstractions`. TickerQ is the only provider today; Quartz.NET and Hangfire are planned. A provider implements a small root interface and whichever feature interfaces its scheduler supports. The dashboard hides everything a provider doesn't support.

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
| `IJobStatistics` | The Overview, and the change token that drives live updates. |
| `IHostController` | The host status and controls in the top bar. |

## Rules for providers

- **Filter in the database.** Every query carries `AllowedFunctions`, set by JobPilot from the caller's permissions. When it isn't null, return only jobs whose function is in it.
- **Don't check permissions yourself.** JobPilot's `JobService` does that before calling you. Don't call providers from anywhere else.
- **Throw JobPilot exceptions**: `NotFoundException`, `JobPilotValidationException`, `NotSupportedByProviderException`. The API turns them into 404, 400 and 501.
- **Never tie job execution to the caller's `CancellationToken`.** Use it for queries, not for anything that starts work in the background.
- **Keep `GetChangeTokenAsync` cheap.** It's polled every few seconds while dashboards are open.

## Registering

```csharp
public static JobPilotBuilder AddMySchedulerProvider(this JobPilotBuilder builder)
{
    builder.Services.AddSingleton<IJobProvider, MySchedulerProvider>();
    return builder;
}
```

See `src/JobPilot.TickerQ` for a complete provider.
