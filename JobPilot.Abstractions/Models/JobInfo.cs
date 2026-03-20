using System;
using System.Collections.Generic;

namespace JobPilot.Abstractions.Models;

public class JobInfo
{
    public string Id { get; set; } = string.Empty;
    public string FunctionName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string QueueName { get; set; } = "default";
    public JobStatus Status { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? ExecutedAt { get; set; }
    public DateTime? ExecutionTime { get; set; } // When it was scheduled to run
    
    // Extensibility for provider-specific details like TickerQ "RunCondition" or Hangfire metadata
    public Dictionary<string, string> Metadata { get; set; } = new();
}
