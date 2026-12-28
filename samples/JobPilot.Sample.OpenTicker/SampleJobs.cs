using JobPilot;
using OpenTicker.Utilities.Base;

namespace JobPilot.Sample.OpenTicker;

public sealed record InvoiceRequest(string CustomerId, string Month);

public sealed record PaymentRequest(string OrderId, decimal Amount, string Currency);

/// <summary>Example job functions. [JobGroup] puts them into JobPilot job groups.</summary>
public sealed class SampleJobs
{
    private readonly ILogger<SampleJobs> _logger;

    public SampleJobs(ILogger<SampleJobs> logger)
    {
        _logger = logger;
    }

    [TickerFunction("Heartbeat")]
    public Task HeartbeatAsync(TickerFunctionContext context, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Heartbeat at {Time}", DateTimeOffset.UtcNow);
        return Task.CompletedTask;
    }

    [JobGroup("grp_finance", "Finance & Invoicing")]
    [TickerFunction("Payment.Process")]
    public async Task ProcessPaymentAsync(TickerFunctionContext<PaymentRequest> context, CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        if (Random.Shared.NextDouble() < 0.25)
        {
            throw new HttpRequestException("Response status code does not indicate success: 503 (Service Unavailable).");
        }

        _logger.LogInformation("Charged order {Order}", context.Request?.OrderId);
    }

    [JobGroup("grp_finance", "Finance & Invoicing")]
    [TickerFunction("Invoice.Generate")]
    public async Task GenerateInvoiceAsync(TickerFunctionContext<InvoiceRequest> context, CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
        _logger.LogInformation("Generated invoice for {Customer} ({Month})", context.Request?.CustomerId, context.Request?.Month);
    }

    [JobGroup("grp_system", "System Maintenance")]
    [TickerFunction("System.Cleanup")]
    public async Task CleanupAsync(TickerFunctionContext context, CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
    }

    [JobGroup("grp_system", "System Maintenance")]
    [JobGroup("grp_finance", "Finance & Invoicing")]
    [TickerFunction("Auditing.Archive")]
    public async Task ArchiveAsync(TickerFunctionContext context, CancellationToken cancellationToken)
    {
        // Long enough to see it running and to try Stop.
        await Task.Delay(TimeSpan.FromSeconds(45), cancellationToken);
    }

    [JobGroup("grp_trading", "Trading Operations")]
    [TickerFunction("Trade.Execute")]
    public async Task ExecuteTradeAsync(TickerFunctionContext context, CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        if (Random.Shared.NextDouble() < 0.1)
        {
            throw new TimeoutException("The exchange didn't answer within 30 seconds.");
        }
    }
}
