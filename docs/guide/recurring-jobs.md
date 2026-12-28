# Recurring jobs

Recurring jobs run a function on a cron schedule.

## In the dashboard

**Recurring** lists every schedule with its expression in plain English, when it runs next, and its last 10 results. From there you can:

- **Pause or resume** with the switch. A paused job doesn't run until resumed; runs already planned are dropped.
- **Run now** without waiting for the schedule.
- **Edit** the function, schedule, arguments and retry policy. The form shows the next 5 runs in your time zone as you type.
- Open the **history** panel: success rate, median duration, every run with its error, and deleting individual run records.
- Switch to **Timeline** to see the last and next 24 hours at once.

Each action needs the matching permission (Pause, Run, Edit, Delete) for that function.

## From code

Recurring jobs you create in code with OpenTicker appear automatically:

```csharp
[TickerFunction("Reports.Nightly", "0 0 2 * * *")]
public Task NightlyAsync(TickerFunctionContext context, CancellationToken ct) => ...;
```

## From the API

```bash
curl -X POST https://your-site/jobpilot/api/v1/recurring \
  -H "X-JobPilot-ApiKey: $KEY" -H "Content-Type: application/json" \
  -d '{ "function": "Reports.Nightly", "cron": "0 0 2 * * *", "retries": 2, "retryIntervalsSeconds": [60, 300] }'

curl -X POST https://your-site/jobpilot/api/v1/recurring/{id}/pause  -H "X-JobPilot-ApiKey: $KEY"
curl -X POST https://your-site/jobpilot/api/v1/recurring/{id}/trigger -H "X-JobPilot-ApiKey: $KEY"
```
