using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JobPilot.Web.Services
{
    public class JobPilotLiveMonitorService : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<JobPilotLiveMonitorService> _logger;

        // The single global event that Blazor pages will subscribe to
        public event Action? OnStateChanged;

        // Cached global state
        public bool IsHostRunning { get; private set; }
        public int ActiveJobsCount { get; private set; }
        private string _lastStateHash = string.Empty;

        public JobPilotLiveMonitorService(IServiceProvider serviceProvider, ILogger<JobPilotLiveMonitorService> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("JobPilot Live Monitor Background Service starting...");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    bool stateChanged = false;

                    // We must create a scope because IJobProviderManager might be scoped
                    using var scope = _serviceProvider.CreateScope();
                    var hostScheduler = scope.ServiceProvider.GetRequiredService<global::TickerQ.Utilities.Interfaces.ITickerQHostScheduler>();
                    var jobManager = scope.ServiceProvider.GetRequiredService<global::JobPilot.Core.Managers.IJobProviderManager>();

                    // 1. Check if the engine is online
                    var currentRunningStatus = hostScheduler.IsRunning;
                    if (currentRunningStatus != IsHostRunning)
                    {
                        IsHostRunning = currentRunningStatus;
                        stateChanged = true;
                    }

                    // 2. Check the global history to detect new executions (including Cron)
                    if (IsHostRunning)
                    {
                        var historyResult = await jobManager.GetRecentGlobalHistoryAsync(pageSize: 20);
                        if (historyResult?.Items != null)
                        {
                            // Create a simple hash of IDs + Statuses to detect changes
                            var stateHash = string.Join("|", historyResult.Items.Select(j => $"{j.Id}:{j.Status}"));
                            var currentActiveCount = historyResult.Items.Count(j => j.Status == global::JobPilot.Abstractions.Models.JobStatus.Processing);

                            if (ActiveJobsCount != currentActiveCount || _lastStateHash != stateHash)
                            {
                                ActiveJobsCount = currentActiveCount;
                                _lastStateHash = stateHash;
                                stateChanged = true;
                            }
                        }
                    }

                    // 3. Emit a global event if anything changed
                    if (stateChanged)
                    {
                        NotifyStateChanged();
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Error occurred while polling global JobPilot state in LiveMonitorService.");
                }

                // Wait 2.5 seconds before checking global state again.
                // This is a single global timer, so it creates virtually zero load.
                await Task.Delay(2500, stoppingToken);
            }
        }

        private void NotifyStateChanged()
        {
            try
            {
                OnStateChanged?.Invoke();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error invoking OnStateChanged event handlers.");
            }
        }
    }
}
