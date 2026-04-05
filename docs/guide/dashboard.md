# Using the Dashboard

JobPilot includes a powerful, built-in dashboard for monitoring and managing your background jobs in real-time.

![Main Dashboard](/images/dashboard_main.webp)

## Enabling the Dashboard

To enable the dashboard, set `EnableDashboard` to `true` in your `JobPilotOptions` and map the dashboard route in `Program.cs`.

```csharp
builder.Services.AddJobPilot(options => 
{
    options.EnableDashboard = true;
});

// ...

var app = builder.Build();

// Map the dashboard endpoint
app.MapJobPilotDashboard();
```

## Key Modules

### Job Monitoring

Track the status of all your background jobs:

- **Pending**: Jobs that are queued and waiting to be processed.
- **Processing**: Jobs that are currently running.
- **Succeeded**: Jobs that have completed successfully.
- **Failed**: Jobs that encountered an error during execution.

![Job List](/images/job_list.webp)

### Recurring Jobs

Monitor and manage your scheduled tasks:

- View upcoming execution times.
- Trigger recurring jobs manually.
- Pause and resume scheduled tasks.

![Recurring Jobs View](/images/recurring_jobs.webp)

### Job History

Audit all job executions:

- View detailed logs for each job run.
- Examine arguments, return values, and error messages.
- Filter by provider, job name, or status.

## Dashboard Customization

You can customize the dashboard's appearance and behavior via `JobPilotOptions`:

- **RoutePrefix**: Change the default URL (`/jobpilot`).
- **DashboardTitle**: Set a custom title for the dashboard page.
- **Theme**: Light/Dark mode support (coming soon).

The dashboard is built with **Blazor** and **Microsoft Fluent UI**, ensuring a responsive and premium experience across all devices.
