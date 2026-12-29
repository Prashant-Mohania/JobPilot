# Several servers

Jobs and the dashboard can run on different servers. They share your scheduler's storage, so the dashboard shows every job whichever server runs it.

A scheduler only tells JobPilot about jobs on its own server. To see the others as they happen, connect the servers through Redis. Without Redis everything still works, but changes made elsewhere can take up to 30 seconds to show.

## Dashboard servers

```bash
dotnet add package JobPilot.Redis --prerelease
```

```csharp
builder.Services.AddJobPilot(builder.Configuration)
    .UseSqlServerStorage(connectionString)
    .AddHangfireProvider()
    .UseRedisLiveUpdates("redis.company.local:6379");
```

Run as many of these as you like. To keep jobs off a dashboard server, configure the scheduler there without its workers:

| Scheduler | On a server that only has the dashboard |
|---|---|
| Hangfire | Leave out `AddHangfireServer()` |
| Quartz.NET | Leave out `AddQuartzHostedService()`. Use a clustered job store |
| OpenTicker | Call `options.DisableBackgroundServices()` in `AddOpenTicker` |

## Servers that only run jobs

Add your scheduler's provider and `JobPilot.Redis`, but not `JobPilot.Web`:

```csharp
builder.Services.AddJobPilotWorker()
    .AddHangfireProvider()
    .UseRedisLiveUpdates("redis.company.local:6379");
```

This adds no pages, no API and no sign-in.

**Quartz.NET also needs JobPilot's storage here**, the same database as the dashboard, because JobPilot records Quartz's run history. The dashboard server creates the tables, so start it first:

```csharp
builder.Services.AddJobPilotWorker()
    .UseSqlServerStorage(connectionString)
    .AddQuartzProvider()
    .UseRedisLiveUpdates("redis.company.local:6379");
```

**OpenTicker** doesn't report its changes to JobPilot yet, so worker servers don't need this. Dashboards check it every 3 seconds instead, and find jobs on every server.

## Things to know

- **Only the scheduler's name and the kind of change go through Redis**, never job names, arguments or results.
- **If Redis is down, jobs aren't affected.** The dashboard falls back to its 30-second check, and catches up when Redis is back.
- **If several apps or environments share a Redis server**, give each its own channel: `UseRedisLiveUpdates("…", o => o.ChannelName = "orders-staging")`. All servers of one app must use the same name.
- **Stopping a running job still depends on the scheduler.** With Quartz.NET and OpenTicker, it works only from the server that runs the job.
