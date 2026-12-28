using OpenTicker.Utilities;
using OpenTicker.Utilities.Entities;
using OpenTicker.Utilities.Interfaces.Managers;

namespace JobPilot.Sample.OpenTicker;

/// <summary>Adds a few recurring and one-time jobs the first time the sample runs, so the dashboard has something to show.</summary>
internal sealed class DemoData : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<DemoData> _logger;

    public DemoData(IServiceProvider services, ILogger<DemoData> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let OpenTicker finish starting (function discovery, seeding) first.
        await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);

        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<global::OpenTicker.EntityFrameworkCore.DbContextFactory.OpenTickerDbContext>();
        if (db.Set<CronTickerEntity>().Any())
        {
            return;
        }

        var cron = _services.GetRequiredService<ICronTickerManager<CronTickerEntity>>();
        var time = _services.GetRequiredService<ITimeTickerManager<TimeTickerEntity>>();

        await cron.AddAsync(new CronTickerEntity { Function = "Heartbeat", Expression = "0 * * * * *", Description = "Pings downstream services" }, stoppingToken);
        await cron.AddAsync(new CronTickerEntity
        {
            Function = "Payment.Process", Expression = "*/30 * * * * *", Description = "Settles pending card payments", Retries = 2,
            RetryIntervals = new[] { 5, 15 },
            Request = TickerHelper.CreateTickerRequest(new { orderId = "ORD-20931", amount = 1499.00m, currency = "INR" })
        }, stoppingToken);
        await cron.AddAsync(new CronTickerEntity { Function = "System.Cleanup", Expression = "0 */5 * * * *", Description = "Purges temp files older than 7 days" }, stoppingToken);
        await cron.AddAsync(new CronTickerEntity { Function = "Auditing.Archive", Expression = "0 */10 * * * *", Description = "Moves closed audit logs to cold storage" }, stoppingToken);
        await cron.AddAsync(new CronTickerEntity { Function = "Trade.Execute", Expression = "*/20 * * * * *", Description = "Executes queued limit orders", Retries = 1 }, stoppingToken);
        await cron.AddAsync(new CronTickerEntity
        {
            Function = "Invoice.Generate", Expression = "0 30 2 1 * *", Description = "Monthly invoices", IsEnabled = false,
            Request = TickerHelper.CreateTickerRequest(new { customerId = "ACME-001", month = "2026-09" })
        }, stoppingToken);

        var now = DateTime.UtcNow;
        await time.AddAsync(new TimeTickerEntity
        {
            Function = "Invoice.Generate", ExecutionTime = now.AddMinutes(20), Description = "Re-issue September invoice for ACME",
            Request = TickerHelper.CreateTickerRequest(new { customerId = "ACME-001", month = "2026-09" })
        }, stoppingToken);
        await time.AddAsync(new TimeTickerEntity { Function = "System.Cleanup", ExecutionTime = now.AddHours(2), Description = "One-off disk cleanup" }, stoppingToken);

        _logger.LogInformation("Sample: added demo jobs. Open /jobpilot to see them.");
    }
}
