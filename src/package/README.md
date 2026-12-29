# JobPilot

A secure, open source dashboard and REST API for .NET background jobs. It works with OpenTicker, Quartz.NET and Hangfire on .NET 8, 9 and 10.

Install the dashboard, the provider for your scheduler, and storage for JobPilot's users and roles:

| Package | What it's for |
| --- | --- |
| `JobPilot.Web` | The dashboard and REST API |
| `JobPilot.OpenTicker`, `JobPilot.Quartz` or `JobPilot.Hangfire` | Your scheduler |
| `JobPilot.Storage.Sqlite`, `JobPilot.Storage.SqlServer` or `JobPilot.Storage.PostgreSql` | Your database |
| `JobPilot.Redis` | Optional: live updates when jobs run on other servers |

```csharp
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage("Data Source=jobpilot.db")
    .AddOpenTickerProvider();     // or .AddQuartzProvider(), or .AddHangfireProvider()

var app = builder.Build();
app.UseJobPilot();   // /jobpilot, API at /jobpilot/api/v1
```

On .NET 10, also set `<RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>` in your app's project file, or the dashboard stays blank.

[Documentation](https://prashant-mohania.github.io/JobPilot/) · [Source code](https://github.com/Prashant-Mohania/JobPilot) · MIT License
