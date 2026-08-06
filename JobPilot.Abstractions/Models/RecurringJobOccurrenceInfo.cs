using System;

namespace JobPilot.Abstractions.Models;

public class RecurringJobOccurrenceInfo
{
    public string Id { get; set; } = string.Empty;
    public string CronTickerId { get; set; } = string.Empty;
    public JobStatus Status { get; set; }
    public DateTime ExecutedAt { get; set; }
    public long DurationMs { get; set; }
    public string ExceptionMessage { get; set; } = string.Empty;
    public string DiagnosticMessage { get; set; } = string.Empty;
}
