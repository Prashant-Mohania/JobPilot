using TickerQ.DependencyInjection;
using JobPilot.TickerQ.Extensions;
using JobPilot.Web.Extensions;
using Microsoft.EntityFrameworkCore;
using TickerQ.EntityFrameworkCore.DbContextFactory;
using TickerQ.EntityFrameworkCore.DependencyInjection;
using TickerQ.Utilities.Base;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.UseStaticWebAssets();

// --- 1. Web API Services ---
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddControllers();

// --- 2. Plug and Play JobPilot ---
builder.Services.AddJobPilot(builder.Configuration, services =>
{
    services.AddTickerQ(tickerQ =>
    {
        tickerQ.AddTickerQDiscovery([typeof(Program).Assembly]);
        tickerQ.AddOperationalStore(ef =>
        {
            ef.UseTickerQDbContext<TickerQDbContext>(db => db.UseSqlite("Data Source=jobpilot-plugnplay.db"));
        });
    });
});

var app = builder.Build();

// Ensure Database is created
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<TickerQDbContext>().Database.EnsureCreated();
}

// --- 3. Middleware Pipeline ---
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Single call to enable everything JobPilot needs
app.UseJobPilot();

// API Endpoints
app.MapGet("/api/status", () => new { Status = "Plug-and-Play Ready" });
app.MapControllers();

app.Run();

// Example Job
public class ApiExampleJob
{
    [TickerFunction("ApiHeartbeat")]
    public Task HeartbeatAsync(TickerFunctionContext context, System.Threading.CancellationToken cancellationToken)
    {
        Console.WriteLine($"[JobPilot API] Heartbeat executing at {DateTime.Now}");
        return Task.CompletedTask;
    }
}
