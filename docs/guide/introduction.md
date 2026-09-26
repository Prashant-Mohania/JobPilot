# What is JobPilot?

JobPilot adds a dashboard and a REST API to an ASP.NET Core app that runs background jobs. It sits on top of your scheduler; it doesn't replace it. You keep configuring and running TickerQ as usual, and JobPilot gives your team a safe way to watch and operate it.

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
| `JobPilot.TickerQ` | The TickerQ provider. |
| `JobPilot.Storage.Sqlite` / `.SqlServer` / `.PostgreSql` | Where JobPilot keeps its users, roles, groups, keys and preferences. |

JobPilot's own data lives in its own tables (prefixed `jp_`). It never writes to TickerQ's tables directly; every change goes through TickerQ's managers.

## Requirements

- .NET 8, 9 or 10 (.NET 11 will be added when it and TickerQ 11 are released).
- The TickerQ line for your .NET version: 8.3+ on .NET 8, 9.3+ on .NET 9, 10.4+ on .NET 10. The JobPilot packages pick the matching one automatically.
- TickerQ's Entity Framework Core store.
