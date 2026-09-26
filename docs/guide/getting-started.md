# Getting started

This walks through adding JobPilot to an ASP.NET Core app that uses TickerQ with SQLite. The repository's `samples/JobPilot.Sample.TickerQ` is the finished version.

## 1. Install the packages

```bash
dotnet add package TickerQ
dotnet add package TickerQ.EntityFrameworkCore
dotnet add package JobPilot.Web
dotnet add package JobPilot.TickerQ
dotnet add package JobPilot.Storage.Sqlite
```

Use `JobPilot.Storage.SqlServer` or `JobPilot.Storage.PostgreSql` instead of SQLite if you prefer.

## 2. Configure TickerQ and JobPilot

```csharp
using JobPilot;
using Microsoft.EntityFrameworkCore;
using TickerQ.DependencyInjection;
using TickerQ.EntityFrameworkCore.DbContextFactory;
using TickerQ.EntityFrameworkCore.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// TickerQ, as you normally configure it.
builder.Services.AddTickerQ(options =>
{
    options.ConfigureRequestJsonOptions(json => json.PropertyNameCaseInsensitive = true);
    options.AddOperationalStore(ef => ef.UseTickerQDbContext<TickerQDbContext>(db =>
        db.UseSqlite("Data Source=tickerq.db", sqlite => sqlite.MigrationsAssembly(typeof(Program).Assembly.GetName().Name))));
});

// JobPilot: dashboard + API, its storage, and the TickerQ provider.
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage("Data Source=jobpilot.db")
    .AddTickerQProvider();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<TickerQDbContext>().Database.MigrateAsync();
}

app.UseTickerQ();
app.UseJobPilot();   // dashboard at /jobpilot, API at /jobpilot/api/v1

app.Run();
```

`PropertyNameCaseInsensitive` lets jobs created from the dashboard (which sends camelCase JSON) fill PascalCase request records.

## 3. Create TickerQ's tables with migrations

TickerQ adds columns in new versions (8.2 added `IsEnabled` for pausing). Databases created with `EnsureCreated()` never get new columns and crash after an upgrade, so use migrations:

```bash
dotnet ef migrations add InitialTickerQ --context TickerQDbContext --output-dir Migrations/TickerQ
```

If `dotnet ef` can't find the context, add a design-time factory like the sample's `TickerQDesignTimeFactory.cs`.

JobPilot's own tables are created and upgraded automatically on startup (`JobPilot:Storage:AutoMigrate`, on by default).

## 4. Add job functions

```csharp
public sealed class ReportJobs
{
    [JobGroup("grp_reports", "Reporting")]
    [TickerFunction("Reports.Daily")]
    public Task DailyAsync(TickerFunctionContext context, CancellationToken cancellationToken)
    {
        // your work
        return Task.CompletedTask;
    }
}
```

`[JobGroup]` is optional. Groups organise the dashboard and decide who can see which jobs.

## 5. Create the first admin

Run the app and open `/jobpilot`. With no users yet, you're taken to **Set up JobPilot** to create the first admin account. The page closes for good once an admin exists.

To stop someone else from getting there first on a shared server, set `JobPilot:Authentication:RequireSetupToken` to `true`. The setup page then asks for a one-time token that JobPilot writes to the server log on startup.

## 6. Add your team

As the admin, open **Access → Users → Add user**. Local users get a temporary password to share with them; they choose their own at first sign-in. People who sign in with Microsoft Entra ID, LDAP or your own login endpoint are added the same way, with no password. See [Sign-in and security](./security).
