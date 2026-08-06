using System;
using System.Collections.Generic;

namespace JobPilot.Abstractions.Models;

public class RecurringJobInfo
{
    public string Id { get; set; } = string.Empty;
    public string FunctionName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    
    /// <summary>
    /// e.g. "0/5 * * * * ?"
    /// </summary>
    public string CronExpression { get; set; } = string.Empty;
    public string QueueName { get; set; } = "default";
    public DateTime? NextExecution { get; set; }
    public DateTime? LastExecution { get; set; }
    public string LastJobId { get; set; } = string.Empty;
    public JobStatus LastJobStatus { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string JobGroupId { get; set; } = "grp_default";
    public string JobGroupName { get; set; } = "Default Group";

    public Dictionary<string, string> Metadata { get; set; } = new();
}
