# Job Providers

JobPilot is designed to be provider-agnostic. It works by abstracting different background job runners into a common interface.

## TickerQ Provider (Built-in)

The **TickerQ** provider is a high-performance, database-driven job engine that integrates seamlessly with JobPilot.

```bash
dotnet add package JobPilot.TickerQ
```

### Installation

```csharp
builder.Services.AddTickerQAdapter(config => 
{
    config.ConnectionString = builder.Configuration.GetConnectionString("TickerQConnection");
});
```

## Adding Custom Providers

You can add your own job provider by implementing the `IJobProvider` interface.

```csharp
public interface IJobProvider
{
    string Name { get; }
    Task<string> EnqueueAsync(JobRequest request, CancellationToken ct = default);
    Task<IEnumerable<JobInfo>> GetJobsAsync(int page, int pageSize, CancellationToken ct = default);
    // ... more methods
}
```

### Registering Custom Providers

To register your custom provider, add it to the Dependency Injection container:

```csharp
builder.Services.AddScoped<IJobProvider, MyCustomJobProvider>();
```

## Supported Providers

JobPilot's roadmap includes support for the following engines:

- [x] **TickerQ**
- [ ] **Hangfire** (Coming soon)
- [ ] **Quartz.NET** (Coming soon)
- [ ] **Azure Queue Storage** (Planned)
- [ ] **AWS SQS** (Planned)

We welcome community contributions for new adapters!
