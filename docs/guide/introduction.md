# What is JobPilot?

JobPilot adds a dashboard and a REST API to an ASP.NET Core app that runs background jobs. It sits on top of your scheduler; it doesn't replace it. You keep configuring and running OpenTicker, Quartz.NET or Hangfire as usual, and JobPilot gives your team a safe way to watch and operate it.

## What you get

- **Overview** of what ran in the last day, week or two weeks: succeeded, failed, running, and what's due next.
- **Jobs**: every one-time job, with filters, search, bulk retry, stop and delete, and a detail panel with arguments and errors.
- **Recurring jobs**: schedules in plain English, pause and resume, run now, the last 10 results at a glance, full run history, and a 24-hour timeline.
- **Chains**: jobs that run one after another depending on how the previous step ended.
- **Access control**: users, roles, job groups and API keys. Only people an admin adds can sign in.
- **REST API** with the same permissions as the dashboard, for scripts and CI.

## How it fits together

| Package | What it does |
|---|---|
| `JobPilot.Web` | The dashboard (Blazor), sign-in pages and REST API. |
| `JobPilot.Core` | Access rules, the secured job service and live updates. |
| `JobPilot.Abstractions` | The provider contract, for scheduler adapters. |
| `JobPilot.OpenTicker` / `.Quartz` / `.Hangfire` | The provider for your scheduler. Add one. |
| `JobPilot.Redis` | Optional. Live updates when jobs run on [other servers](./several-servers). |
| `JobPilot.Storage.Sqlite` / `.SqlServer` / `.PostgreSql` | Where JobPilot keeps its users, roles, groups, keys and preferences, and the run history for schedulers that have none. |

JobPilot's own data lives in its own tables (prefixed `jp_`). It never writes to your scheduler's tables directly; every change goes through the scheduler's own API.

## What each scheduler supports

| | [OpenTicker](./openticker) | [Quartz.NET](./quartz) | [Hangfire](./hangfire) |
|---|---|---|---|
| One-time and recurring jobs | Yes | Yes | Yes |
| Run now, stop, retry by hand | Yes | Yes | Yes |
| Pause a schedule | Yes | Yes | No |
| Chains | Yes | No | No |
| Retry settings per job | Yes | No | In code |
| Start and stop the host | Yes | Yes | No |
| Run history kept by | OpenTicker | JobPilot | Hangfire, about a day by default |

The dashboard hides what your scheduler doesn't support.

## Requirements

- .NET 8, 9 or 10.
- One of these schedulers:
  - OpenTicker 1.0, with its Entity Framework Core store.
  - Quartz.NET 3.x.
  - Hangfire 1.8.
