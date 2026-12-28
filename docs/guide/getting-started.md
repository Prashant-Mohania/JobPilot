# Getting started

This walks through adding JobPilot to an ASP.NET Core app that uses [OpenTicker](./openticker) with SQLite. For another scheduler, see [Quartz.NET](./quartz) or [Hangfire](./hangfire) for steps 1 to 4, then come back for the admin account. The repository's `samples/JobPilot.Sample.OpenTicker` is the finished version.

## 1. Install the packages

JobPilot and OpenTicker are previews, and their packages aren't on NuGet yet. Build JobPilot's with the .NET 10 SDK; OpenTicker's are already in the same folder:

```bash
git clone https://github.com/Prashant-Mohania/JobPilot.git
cd JobPilot
dotnet pack JobPilot.slnx -c Release -o local-packages
dotnet nuget add source "$PWD/local-packages" --name jobpilot-local
```

Then, in your app's folder:

```bash
dotnet add package OpenTicker --prerelease
dotnet add package OpenTicker.EntityFrameworkCore --prerelease
dotnet add package JobPilot.Web --prerelease
dotnet add package JobPilot.OpenTicker --prerelease
dotnet add package JobPilot.Storage.Sqlite --prerelease
dotnet add package Microsoft.EntityFrameworkCore.Sqlite --version "10.0.*"
dotnet add package Microsoft.EntityFrameworkCore.Design --version "10.0.*"
```

On .NET 8 or 9, use `8.0.*` or `9.0.*` for the last two.

Use `JobPilot.Storage.SqlServer` or `JobPilot.Storage.PostgreSql` instead of SQLite if you prefer.

### .NET 10: include Blazor's script {#net-10-include-blazor-s-script}

On .NET 10, add this to your app's project file:

```xml
<PropertyGroup>
  <RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>
</PropertyGroup>
```

.NET 10 leaves Blazor's script out of apps that have no `.razor` files of their own. Without it, the dashboard stays blank after sign-in, and JobPilot logs an error at startup.

## 2. Configure OpenTicker and JobPilot

```csharp
using JobPilot;
using Microsoft.EntityFrameworkCore;
using OpenTicker.DependencyInjection;
using OpenTicker.EntityFrameworkCore.DbContextFactory;
using OpenTicker.EntityFrameworkCore.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// OpenTicker, as you normally configure it.
builder.Services.AddOpenTicker(options =>
{
    options.ConfigureRequestJsonOptions(json => json.PropertyNameCaseInsensitive = true);
    options.AddOperationalStore(ef => ef.UseOpenTickerDbContext<OpenTickerDbContext>(db =>
        db.UseSqlite("Data Source=openticker.db", sqlite => sqlite.MigrationsAssembly(typeof(Program).Assembly.GetName().Name))));
});

// JobPilot: dashboard + API, its storage, and the OpenTicker provider.
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage("Data Source=jobpilot.db")
    .AddOpenTickerProvider();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<OpenTickerDbContext>().Database.MigrateAsync();
}

app.UseOpenTicker();
app.UseJobPilot();   // dashboard at /jobpilot, API at /jobpilot/api/v1

app.Run();
```

`PropertyNameCaseInsensitive` lets jobs created from the dashboard (which sends camelCase JSON) fill PascalCase request records.

## 3. Create OpenTicker's tables with migrations

OpenTicker adds columns in new versions. Databases created with `EnsureCreated()` never get new columns and crash after an upgrade, so use migrations.

`dotnet ef` can't find `OpenTickerDbContext` by itself, so first add the [design-time factory](https://prashant-mohania.github.io/OpenTicker/guide/storage#create-the-migration) from OpenTicker's documentation to your app. Then run:

```bash
dotnet ef migrations add InitialOpenTicker --context OpenTickerDbContext --output-dir Migrations/OpenTicker
```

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
