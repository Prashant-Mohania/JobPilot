using JobPilot;
using JobPilot.Sample.OpenTicker;
using Microsoft.EntityFrameworkCore;
using OpenTicker.DependencyInjection;
using OpenTicker.EntityFrameworkCore.DbContextFactory;
using OpenTicker.EntityFrameworkCore.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// 1. OpenTicker, configured the way you normally would. Its tables are created by EF migrations
//    (Migrations/OpenTicker), so upgrading OpenTicker never leaves the database behind.
var openTickerConnection = builder.Configuration.GetConnectionString("OpenTicker") ?? "Data Source=openticker.db";
builder.Services.AddOpenTicker(options =>
{
    // Accept camelCase request JSON (what the dashboard and most APIs send) for PascalCase request records.
    options.ConfigureRequestJsonOptions(json => json.PropertyNameCaseInsensitive = true);
    options.AddOperationalStore(ef => ef.UseOpenTickerDbContext<OpenTickerDbContext>(db =>
        db.UseSqlite(openTickerConnection, sqlite => sqlite.MigrationsAssembly(typeof(Program).Assembly.GetName().Name))));
});

// 2. JobPilot: dashboard + API, its own storage, and the OpenTicker provider.
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqliteStorage(builder.Configuration.GetConnectionString("JobPilot") ?? "Data Source=jobpilot.db")
    .AddOpenTickerProvider();

if (builder.Configuration.GetValue("Sample:SeedDemoData", false))
{
    builder.Services.AddHostedService<DemoData>();
}

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<OpenTickerDbContext>().Database.MigrateAsync();
}

app.UseOpenTicker();
app.UseJobPilot();
app.MapGet("/", () => Results.Redirect("/jobpilot"));

app.Run();

/// <summary>Exposed for integration tests (WebApplicationFactory).</summary>
public partial class Program;
