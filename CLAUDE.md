# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project purpose

JobPilot is a secure dashboard (Blazor Server) and REST API for .NET background-job schedulers. Providers: OpenTicker, Quartz.NET and Hangfire; more can follow, so keep Core, Web and Abstractions scheduler-agnostic. Hard rule: **only users an admin has added can sign in**, whatever the sign-in method; nothing is auto-provisioned.

## Commands

```bash
dotnet build JobPilot.slnx                      # warnings are errors
dotnet test JobPilot.slnx                       # all tests on every target framework (Web.Tests start the sample host)
dotnet test JobPilot.slnx -f net10.0            # one framework (this machine has .NET 8 and 10 runtimes, not 9)
dotnet test tests/JobPilot.Core.Tests --filter "FullyQualifiedName~AccountServiceTests.Unknown_username_cannot_sign_in"
dotnet run --project samples/JobPilot.Sample.OpenTicker              # http://localhost:5080/jobpilot (Quartz sample: 5081, Hangfire: 5082)
cd docs && npm run docs:dev                     # VitePress docs
```

EF migrations (tool pinned in `dotnet-tools.json`; run `dotnet tool restore` first):

```bash
# JobPilot's own tables: one migrations project per database
dotnet ef migrations add <Name> --project src/JobPilot.Storage.Sqlite --startup-project src/JobPilot.Storage.Sqlite --context JobPilotDbContext --output-dir Migrations --framework net8.0
# repeat for src/JobPilot.Storage.SqlServer and src/JobPilot.Storage.PostgreSql
# OpenTicker's tables in the sample
dotnet ef migrations add <Name> --project samples/JobPilot.Sample.OpenTicker --context OpenTickerDbContext --output-dir Migrations/OpenTicker
```

Stop a running sample before building tests; it locks the DLLs.

## Build conventions

- Every project multi-targets `$(JobPilotTargetFrameworks)` = `net8.0;net9.0;net10.0` (Directory.Build.props). Package versions are chosen per target framework in `Directory.Packages.props` (Microsoft.* 8/9/10). To add .NET 11: add a `net11.0` block there and append the TFM. `TreatWarningsAsErrors` is on, and that includes NuGet's vulnerability warnings.
- **OpenTicker** (the fork of TickerQ at github.com/Prashant-Mohania/OpenTicker) comes from nuget.org. Never use TickerQ 8.5/9.5/10.5 or later: they are commercial.
- .NET 10 hosts need `<RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>`, or `blazor.web.js` is missing and the dashboard is blank.
- Version-specific code uses `#if NET10_0_OR_GREATER`.
- `.razor` files use inline `style` only to set CSS variables (`style="--c: #hex"`); CI enforces it. Colours come only from `src/JobPilot.Web/wwwroot/css/tokens.css`.

## Architecture

- `src/JobPilot.Abstractions`: provider contract (`IJobProvider` + feature interfaces `IOneTimeJobs`, `IRecurringJobs`, `IChainJobs`, `IJobStatistics`, `IHostController`, `IFunctionCatalog`), job DTOs and queries, exceptions, `[JobGroup]`.
- `src/JobPilot.Core`: `JobService` is the **only** path from UI/API to providers. It resolves the caller (`IAccessResolver`), filters queries via `AllowedFunctions`, and checks permissions (`JobPilotAuthorizer`: group scope first, then the first matching role rule wins). Also `AccountService` (sign-in, lockout, setup, external sign-in that never creates users), `AccessAdminService` (users/roles/groups/API keys, admin only, last-admin guard), `PreferenceService`, `JobChangeMonitor` (live updates: groups changes from providers' `IJobChangeFeed`, `JobService` and other servers' `IJobChangeChannel`, and hands them to open pages; it never reads the database) and `JobPilotStartup` (migrate, seed built-in roles, sync config API keys, scan `[JobGroup]`).
- `src/JobPilot.Storage.*`: EF Core `JobPilotDbContext` (tables prefixed `jp_`) and stores; the per-database projects hold migrations and `Use{Db}Storage()`.
- `src/JobPilot.OpenTicker`: `OpenTickerJobProvider<TTime,TCron>` (partial class split by feature) over OpenTicker's persistence provider and managers. Pause = `CronTickerEntity.IsEnabled`; chains are at most 3 steps; run-now for recurring = insert occurrence + `AcquireImmediateCronOccurrencesAsync` + `IOpenTickerDispatcher`. **Pass `CancellationToken.None` to manager Add/Update and dispatch calls**: OpenTicker ties job execution to that token.
- `src/JobPilot.Quartz`: recurring job = repeating trigger, one-time job = single-fire trigger. Quartz keeps no history, so `QuartzRunRecorder` (a job listener) writes runs to `IRunHistoryStore` (`jp_runs`) and reports them. No chains or per-job retries.
- `src/JobPilot.Hangfire`: reads through Hangfire's monitoring API, at most `MaxJobsPerState` jobs per state. No pause, host control or chains.
- `JobFunctionCatalog` (Core) finds `[JobFunction]` classes (Quartz) and methods (Hangfire).
- `src/JobPilot.Redis`: `UseRedisLiveUpdates()`, the `IJobChangeChannel` between servers. `AddJobPilotWorker()` (Core) is for servers that run jobs without the dashboard. Its tests run only when `JOBPILOT_TEST_REDIS` is set, for example `localhost:6379`.
- **Live updates never touch the database.** Pages load once, then `src/JobPilot.Web/Live` applies `JobChange` messages to what they hold. `JpPageBase.Apply` must not load anything.
- `src/JobPilot.Web`: `AddJobPilot()` / `UseJobPilot()` mount the dashboard in its own `app.Map(RoutePath)` branch with named auth schemes (`JobPilot`, `JobPilot.Cookies`, `JobPilot.ApiKey`, `JobPilot.EntraId`), so the host's own auth is untouched. REST API in `Api/JobPilotApi.cs`. Components: `Kit/` (Jp* UI kit, `JpPageBase` with live changes and URL query helpers), `Layout/ShellLayout`, `Pages/*` (interactive), `Account/*` (static SSR login, setup, change password). The cookie holds identity only; permissions are resolved per request.
- `samples/`: one host per scheduler. `JobPilot.Sample.OpenTicker` is the reference host; its `Program` is used by the integration tests.
- `tests/`: `Core.Tests` (in-memory SQLite `TestHost`), `Providers.Tests` (Quartz and Hangfire against real in-memory schedulers), `Web.Tests` (`JobPilotFactory` = sample host on temp SQLite files; posts real SSR forms with antiforgery tokens), `Web.ComponentTests` (bUnit kit tests and `ThemeContrastTests`, which parses tokens.css for WCAG contrast).

## Active work

`plans/2026-09-architecture-and-redesign.md` holds the plan, the decisions and the implementation status with follow-ups. The approved designs are on the canvas linked there. New screens or visual changes get a canvas mockup and the user's approval before UI code changes.
