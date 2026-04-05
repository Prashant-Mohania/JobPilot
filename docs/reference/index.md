# API Reference

This page provides a technical summary of the core interfaces and models in JobPilot.

## IJobProviderManager

The primary entry point for managing jobs from your application code.

### Methods

| Method | Parameters | Description |
| :--- | :--- | :--- |
| `CreateJobAsync` | `string provider, JobRequest req` | Enqueues a new background job. |
| `TriggerRecurringJobAsync` | `string provider, string jobId` | Triggers a recurring job immediately. |
| `CreateChainJobAsync` | `string provider, ChainJobRequest req` | Creates a new job sequence. |
| `GetJobsAsync` | `string provider, JobStatus? status, int page, int pageSize` | Returns a paginated list of jobs. |
| `GetAvailableFunctionsAsync` | `string provider` | Lists all functions registered with the provider. |

## Core Models

### JobRequest

Used to enqueue a new background job.

```csharp
public class JobRequest
{
    public string FunctionName { get; set; }
    public string Description { get; set; }
    public DateTime? ExecutionTime { get; set; } // For delayed jobs
    public int Retries { get; set; }
    public string? ArgumentsJson { get; set; }
}
```

### RecurringJobRequest

Used to create or update a scheduled task.

```csharp
public class RecurringJobRequest
{
    public string FunctionName { get; set; }
    public string Description { get; set; }
    public string CronExpression { get; set; } // e.g. "0 0 * * *"
    public int Retries { get; set; }
    public string? ArgumentsJson { get; set; }
}
```

### ChainJobRequest

Used to define a sequence of jobs.

```csharp
public class ChainJobRequest
{
    public string Name { get; set; }
    public string BaseFunctionName { get; set; }
    public List<ChainJobStep> Steps { get; set; }
}
```

## IJobProvider Interface

If you are building a custom adapter for a new job engine, you must implement this interface.

```csharp
public interface IJobProvider
{
    string DisplayName { get; }
    bool IsConfigured { get; }
    Task<string> EnqueueAsync(JobRequest request, CancellationToken ct = default);
    Task<PaginatedList<JobInfo>> GetJobsAsync(JobStatus? status, int page, int pageSize, CancellationToken ct = default);
    // ... complete list in IJobProvider.cs
}
```
