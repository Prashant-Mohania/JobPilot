using JobPilot;
using JobPilot.Sample.TickerQ;
using Microsoft.EntityFrameworkCore;
using TickerQ.DependencyInjection;
using TickerQ.EntityFrameworkCore.DbContextFactory;
using TickerQ.EntityFrameworkCore.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// 1. TickerQ, configured the way you normally would. Its tables are created by EF migrations
//    (Migrations/TickerQ), so upgrading TickerQ never leaves the database behind.
var tickerQConnection = builder.Configuration.GetConnectionString("TickerQ") ?? "Data Source=tickerq.db";
builder.Services.AddTickerQ(options =>
{
    // Accept camelCase request JSON (what the dashboard and most APIs send) for PascalCase request records.
    options.ConfigureRequestJsonOptions(json => json.PropertyNameCaseInsensitive = true);
    options.AddOperationalStore(ef => ef.UseTickerQDbContext<TickerQDbContext>(db =>
        db.UseSqlite(tickerQConnection, sqlite => sqlite.MigrationsAssembly(typeof(Program).Assembly.GetName().Name))));
});

// 2. JobPilot: dashboard + API, its own storage, and the TickerQ provider.
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage(builder.Configuration.GetConnectionString("JobPilot") ?? "Data Source=jobpilot.db")
    .AddTickerQProvider();

if (builder.Configuration.GetValue("Sample:SeedDemoData", false))
{
    builder.Services.AddHostedService<DemoData>();
}

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<TickerQDbContext>().Database.MigrateAsync();
}

app.UseTickerQ();
app.UseJobPilot();
app.MapGet("/", () => Results.Redirect("/jobpilot"));

app.Run();

/// <summary>Exposed for integration tests (WebApplicationFactory).</summary>
public partial class Program;
