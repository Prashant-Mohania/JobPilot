namespace JobPilot.Abstractions.Models;

public enum JobStatus
{
    Enqueued,       // Pending / Idle
    Processing,     // InProgress
    Succeeded,      // Done / DueDone
    Failed,
    Deleted,        // Cancelled / Skipped
    Scheduled
}
