# Getting Started

Follow these steps to integrate **JobPilot** into your .NET application.

## 1. Install the NuGet Package

You can install the **JobPilot.Core** package and any required adapters (e.g., JobPilot.TickerQ) via the .NET CLI or NuGet Package Manager.

```bash
dotnet add package JobPilot.Core
dotnet add package JobPilot.TickerQ
```

## 2. Register Services

In your `Program.cs` or `Startup.cs`, register the **JobPilot** services and configurations using Dependency Injection.

```csharp
using JobPilot.Core.Extensions;
using JobPilot.TickerQ.Extensions;

var builder = WebApplication.CreateBuilder(args);

// Add JobPilot with options
builder.Services.AddJobPilot(options => 
{
    options.ApplicationName = "MyApp";
    options.EnableDashboard = true;
});

// Add TickerQ as a provider
builder.Services.AddTickerQAdapter(config => 
{
    config.ConnectionString = builder.Configuration.GetConnectionString("TickerQConnection");
});

var app = builder.Build();
```

## 3. Basic Usage

You can now inject `IJobProviderManager` into your services or controllers to interact with jobs.

```csharp
public class MyService(IJobProviderManager jobManager)
{
    public async Task CreateAJob()
    {
        var requestId = await jobManager.CreateJobAsync("TickerQ", new JobRequest
        {
            FunctionName = "SendWelcomeEmail",
            Arguments = new { Email = "user@example.com" }
        });
        
        Console.WriteLine($"Job created with ID: {requestId}");
    }
}
```

## 4. Launch the Dashboard

If you enabled the dashboard, you can access it at the configured route (default: `/jobpilot`).

```csharp
app.MapJobPilotDashboard();
```

Now you're ready to start building powerful background job workflows with **JobPilot**!
