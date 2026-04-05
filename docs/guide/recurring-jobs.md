# Recurring Jobs

Recurring jobs are background tasks that run repeatedly according to a specified schedule. JobPilot provides a first-class interface for managing these schedules using standard Cron expressions.

![Recurring Jobs](/images/recurring_jobs.webp)

## Creating a Recurring Job

You can define a recurring job using the `IJobProviderManager` by providing a `RecurringJobRequest`.

```csharp
await jobManager.CreateRecurringJobAsync("TickerQ", new RecurringJobRequest
{
    FunctionName = "CleanupLogs",
    Description = "Cleans up old application logs every midnight",
    CronExpression = "0 0 * * *", // Every midnight
    ArgumentsJson = "{ \"days\": 30 }"
});
```

### Cron Expressions

JobPilot supports standard Cron expressions. Here are some common examples:

| Schedule | Cron Expression |
| :--- | :--- |
| Every minute | `* * * * *` |
| Every hour | `0 * * * *` |
| Every day at midnight | `0 0 * * *` |
| Every Monday at 8 AM | `0 8 * * 1` |

## Monitoring Schedules

In the **Recurring Jobs** tab of the dashboard, you can monitor:

- **Next Execution**: The exact time the job is scheduled to run next.
- **Last Execution**: The timestamp and status of the most recent run.
- **Execution History**: A detailed list of all past runs for this specific recurring task.

## Manual Triggers

Sometimes you need to run a scheduled job immediately without waiting for the next interval. You can do this via the dashboard or programmatically:

```csharp
await jobManager.TriggerRecurringJobAsync("TickerQ", "CleanupLogs");
```

## Pausing and Deleting

- **Delete**: Completely removes the recurring job definition.
- **Update**: Change the Cron expression or arguments without recreated the job.
