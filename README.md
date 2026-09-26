# JobPilot

A secure dashboard and REST API for .NET background jobs, starting with [TickerQ](https://github.com/Arcenox-co/TickerQ).

- **Only people an admin adds can sign in**: local passwords, Microsoft Entra ID, LDAP or your own login endpoint.
- **Roles and job groups** decide what each person or API key can see and do, in the dashboard and the API alike.
- **Real data**: what ran, what failed and why, what runs next. Pause, resume, run now, retry, stop, chains and run history.
- **Per-person appearance**: light or dark mode and seven colour schemes, all WCAG AA.

## Quick start

```csharp
builder.Services.AddTickerQ(o => o.AddOperationalStore(ef => ef.UseTickerQDbContext<TickerQDbContext>(db => db.UseSqlite("Data Source=tickerq.db"))));

builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage("Data Source=jobpilot.db")
    .AddTickerQProvider();

var app = builder.Build();
app.UseTickerQ();
app.UseJobPilot();   // /jobpilot, API at /jobpilot/api/v1
```

Open `/jobpilot` to create the first admin. Full guide: [docs/guide/getting-started.md](docs/guide/getting-started.md).

## Run the sample

```bash
dotnet run --project samples/JobPilot.Sample.TickerQ
```

Then open http://localhost:5080/jobpilot. The sample adds demo jobs on first run.

## Develop

```bash
dotnet build JobPilot.slnx
dotnet test JobPilot.slnx
cd docs && npm install && npm run docs:dev
```

Targets .NET 8, 9 and 10, with the matching TickerQ line (8.3, 9.3, 10.4). Building needs the .NET 10 SDK; running tests for a framework needs its runtime (`dotnet test -f net8.0`).

## License

MIT
