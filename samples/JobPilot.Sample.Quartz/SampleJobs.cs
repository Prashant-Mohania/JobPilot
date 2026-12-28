using JobPilot;
using Quartz;

namespace JobPilot.Sample.Quartz;

[JobGroup("grp_system", "System Maintenance")]
[JobFunction("System.Cleanup")]
public sealed class CleanupJob : IJob
{
    public Task Execute(IJobExecutionContext context) => Task.Delay(TimeSpan.FromSeconds(1), context.CancellationToken);
}

/// <summary>Quartz fills the properties from the job's arguments.</summary>
[JobGroup("grp_finance", "Finance & Invoicing")]
[JobFunction("Payment.Process", ExampleArguments = """{"orderId":"A-1001","amount":"25.00"}""")]
public sealed class PaymentJob : IJob
{
    private readonly ILogger<PaymentJob> _logger;

    public PaymentJob(ILogger<PaymentJob> logger)
    {
        _logger = logger;
    }

    public string? OrderId { get; set; }

    public decimal Amount { get; set; }

    public async Task Execute(IJobExecutionContext context)
    {
        await Task.Delay(TimeSpan.FromSeconds(2), context.CancellationToken);
        if (string.IsNullOrEmpty(OrderId))
        {
            throw new InvalidOperationException("The payment has no order id.");
        }

        _logger.LogInformation("Charged {Amount} for order {Order}", Amount, OrderId);
    }
}

/// <summary>Runs long enough to try Stop, which cancels <c>context.CancellationToken</c>.</summary>
[JobGroup("grp_finance", "Finance & Invoicing")]
[JobFunction("Report.Build")]
public sealed class ReportJob : IJob
{
    public Task Execute(IJobExecutionContext context) => Task.Delay(TimeSpan.FromSeconds(45), context.CancellationToken);
}
