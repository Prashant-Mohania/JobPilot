# Configuration

JobPilot provides extensive configuration options through standard .NET settings.

## Basic Configuration

You can configure **JobPilotOptions** via Dependency Injection or your `appsettings.json`.

```csharp
builder.Services.AddJobPilot(options => 
{
    options.ApplicationName = "MyApp";
    options.EnableDashboard = true;
    options.RoutePrefix = "job-monitor";
});
```

### Options Breakdown

| Key | Type | Description | Default |
| :--- | :--- | :--- | :--- |
| `ApplicationName` | `string` | The name of your application shown in the dashboard. | `JobPilot` |
| `EnableDashboard` | `bool` | Whether to enable the built-in management dashboard. | `true` |
| `RoutePrefix` | `string` | The URL prefix for the dashboard. | `/jobpilot` |
| `DefaultProvider` | `string` | The job provider to use if none is specified. | `null` |

## TickerQ Integration

If you're using the **TickerQ Adapter**, you can configure it separately:

```csharp
builder.Services.AddTickerQAdapter(config => 
{
    config.ConnectionString = "Server=localhost;Database=JobDb;Integrated Security=SSPI;";
    config.SchemaName = "jobpilot";
    config.PollIntervalSeconds = 30;
});
```

## JSON Configuration Example

You can also define these settings in your `appsettings.json` and bind them:

```json
{
  "JobPilot": {
    "ApplicationName": "JobPilot Demo",
    "EnableDashboard": true,
    "RoutePrefix": "jobs"
  },
  "TickerQ": {
    "ConnectionString": "YourConnectionString"
  }
}
```

```csharp
var jobPilotOptions = builder.Configuration.GetSection("JobPilot").Get<JobPilotOptions>();
builder.Services.AddJobPilot(jobPilotOptions);
```
