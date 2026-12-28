# JobPilot

A secure, open source dashboard and REST API for .NET background jobs. It works with [OpenTicker](docs/guide/openticker.md), [Quartz.NET](docs/guide/quartz.md) and [Hangfire](docs/guide/hangfire.md), and [you can add your own scheduler](docs/reference/index.md).

- **Only people an admin adds can sign in**: local passwords, Microsoft Entra ID, LDAP or your own login endpoint.
- **Roles and job groups** decide what each person or API key can see and do, in the dashboard and the API alike.
- **Real data**: what ran, what failed and why, what runs next. Pause, resume, run now, retry, stop, chains and run history.
- **Per-person appearance**: light or dark mode and seven colour schemes, all WCAG AA.

**[Read the documentation](https://prashant-mohania.github.io/JobPilot/)**

## Quick start

Configure your scheduler as usual, then add JobPilot with the matching provider:

```csharp
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage("Data Source=jobpilot.db")
    .AddOpenTickerProvider();     // or .AddQuartzProvider(), or .AddHangfireProvider()

var app = builder.Build();
app.UseJobPilot();   // /jobpilot, API at /jobpilot/api/v1
```

On .NET 10, also set `<RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>` in your app's project file, or the dashboard stays blank.

Open `/jobpilot` to create the first admin. Full guide: [docs/guide/getting-started.md](docs/guide/getting-started.md).

## Run a sample

```bash
dotnet run --project samples/JobPilot.Sample.OpenTicker -f net10.0    # http://localhost:5080/jobpilot
dotnet run --project samples/JobPilot.Sample.Quartz -f net10.0     # http://localhost:5081/jobpilot
dotnet run --project samples/JobPilot.Sample.Hangfire -f net10.0   # http://localhost:5082/jobpilot
```

## Develop

```bash
dotnet build JobPilot.slnx
dotnet test JobPilot.slnx
cd docs && npm install && npm run docs:dev
```

Targets .NET 8, 9 and 10. See [CONTRIBUTING.md](CONTRIBUTING.md) before you open a pull request, and [SECURITY.md](SECURITY.md) to report a vulnerability. Building needs the .NET 10 SDK; running tests for a framework needs its runtime (`dotnet test -f net8.0`).

## License

JobPilot is released under the [MIT License](LICENSE). Your scheduler has its own: Quartz.NET is Apache-2.0, Hangfire is LGPL-3.0 or commercial, and OpenTicker is MIT or Apache-2.0. JobPilot doesn't use TickerQ, which OpenTicker was forked from, because its later versions are commercial.
