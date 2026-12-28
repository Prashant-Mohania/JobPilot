using Hangfire;
using JobPilot;

namespace JobPilot.Sample.Hangfire;

/// <summary>Example job methods. [JobFunction] names them, [JobGroup] puts them into JobPilot job groups.</summary>
public sealed class SampleJobs
{
    private readonly ILogger<SampleJobs> _logger;

    public SampleJobs(ILogger<SampleJobs> logger)
    {
        _logger = logger;
    }

    [JobGroup("grp_system", "System Maintenance")]
    [JobFunction("System.Cleanup")]
    public Task CleanupAsync(CancellationToken cancellationToken) => Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);

    [JobGroup("grp_finance", "Finance & Invoicing")]
    [JobFunction("Payment.Process")]
    [AutomaticRetry(Attempts = 2)]
    public async Task ProcessPaymentAsync(string orderId, decimal amount, CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        if (string.IsNullOrEmpty(orderId))
        {
            throw new InvalidOperationException("The payment has no order id.");
        }

        _logger.LogInformation("Charged {Amount} for order {Order}", amount, orderId);
    }

    /// <summary>Runs long enough to try Stop, which cancels the token.</summary>
    [JobGroup("grp_finance", "Finance & Invoicing")]
    [JobFunction("Report.Build")]
    public Task BuildReportAsync(CancellationToken cancellationToken) => Task.Delay(TimeSpan.FromSeconds(45), cancellationToken);
}
