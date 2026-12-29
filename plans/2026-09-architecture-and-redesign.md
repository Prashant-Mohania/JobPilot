# JobPilot: architecture, fixes and redesign plan

- **Date:** 2026-09-26 (revised after decisions)
- **Branch at time of writing:** `feat_RBAC`
- **Screen designs:** https://claude.ai/artifact/2WVzGJGbRkmH4QwKyKuM8f (38 screens on 5 canvas pages: Monitor, Access, System & states, Mobile, Colour schemes)
- **Scope:** TickerQ only. Quartz.NET and Hangfire are out of scope for now; the provider contract stays open for them.
- **Status:** Steps 1–5 implemented on 2026-09-26 (see §8). Remaining follow-ups are listed there.

## 1. Goals

1. Secure by default: nothing reachable without authentication, deny by default, the same rules for the UI and the API.
2. A clean provider layer, with TickerQ as the first and only provider for now.
3. Show only real data, and make every TickerQ action do what it says, on the latest TickerQ.
4. A new UI built from a small token-based component set, matching the approved designs, with per-user colour schemes and light/dark mode.
5. Tests and CI from day one.

**Fresh start (D3):** nothing is in production, so there is no backward compatibility to keep. No data migration from the current tables, no old API alias, no upgrade guide. Anything that doesn't fit the new design is deleted; git history keeps it for reference.

## 2. What is wrong today

These findings drive the new design. The current code is being replaced, so each one is closed by building the replacement correctly, not by patching.

Severity: **C** = critical (security), **H** = broken behaviour, **M** = design or maintainability.

| # | Sev | Area | Problem | Where (current code) | Closed in |
|---|-----|------|---------|-------|----------|
| 1 | C | API | REST API has no authentication or authorization. Anyone can create, delete, cancel jobs or stop the host. | `JobPilot.Web/Endpoints/JobPilotApiEndpointExtensions.cs:14` | Step 2 |
| 2 | C | Auth | Basic mode falls back to `Basic.Username/Password` from config. The defaults are `admin` and an empty password, so `admin` with a blank password signs in as Administrator. | `JobPilot.Web/Extensions/JobPilotAppExtensions.cs:135`, `JobPilotOptions.cs` | Step 2 |
| 3 | C | Auth | LDAP sign-in hard-codes the Administrator role. Remote-endpoint sign-in defaults to `DefaultRole = "Administrator"`. | `JobPilotAppExtensions.cs:147`, `JobPilotOptions.cs` | Step 2 |
| 4 | C | API keys | `JobPilotApiKeyMiddleware` is never registered. It reads keys from options, while the API Keys page writes to the database. Keys are stored in plain text. | `JobPilot.Core/Security/JobPilotApiKeyMiddleware.cs`, `DbJobPilotApiKeyStore.cs` | Step 2 |
| 5 | C | Passwords | Passwords are SHA-256 hashed with one salt shared by every user. | `DbJobPilotUserStore.cs:108` | Step 2 |
| 6 | C | Auth | No login throttling or lockout. The login POST reads the form manually, so it skips antiforgery. | `JobPilotAppExtensions.cs:74` | Step 2 |
| 7 | H | RBAC | Job-group and per-function restrictions are never enforced. `CanUserAccessJobGroup` has no callers, and `AllowedFunctions` is never checked. | `JobPilotRbacEvaluator.cs:77` | Step 2 |
| 8 | H | RBAC | Highest-role calculation can downgrade. Only the first rule of a DB role becomes permission claims. Permissions are baked into the cookie, so changes need a re-login. | `JobPilotRbacEvaluator.cs:61`, `JobPilotAppExtensions.cs:250` | Step 2 |
| 9 | H | Access | No screen can create users. Access pages are hidden in Basic mode, which is the mode that uses local users. | `NavMenu.razor:9` | Steps 2 and 4 |
| 10 | H | TickerQ | Updating or triggering a chain does nothing. Chain pagination is applied twice. Cancel deletes the job. `GetJobByIdAsync` returns null. | `TickerQJobProvider.cs` | Step 3 |
| 11 | H | TickerQ | Pause adds "[DISABLED]" to the description; the job still runs. TickerQ 8.2.0+ has a native `CronTickerEntity.IsEnabled`. | `TickerQJobProvider.cs:390` | Step 3 |
| 12 | H | TickerQ | One-time jobs ignore `Priority`, `RetryIntervals`, `TimeZoneId` and `JobGroupId`. Recurring updates drop `RetryIntervals`. | `TickerQJobProvider.cs:299,514` | Step 3 |
| 13 | H | TickerQ | `DueDone` counts as Succeeded in stats but shows as Scheduled in lists. Cancelled and Skipped map to "Deleted". | `TickerQJobProvider.cs:681` | Steps 2 and 3 |
| 14 | H | Perf | Status counts load every ticker into memory. The recurring list runs one query per cron job and loads all of its occurrences. | `TickerQJobProvider.cs:43,463` | Step 3 |
| 15 | H | Dashboard | Made-up numbers: CPU, memory, disk and network from job counts; latency falls back to 145 ms; "System Health: Optimal" is hard-coded; worker names are invented. | `JobPilotDashboard.razor:430-545` | Step 4 |
| 16 | H | Settings | The Settings page saves nothing; Save only shows a toast. | `Pages/Settings.razor:46` | Step 4 |
| 17 | M | Manager | Unknown provider names are silently ignored. Pages call `GetProviders().First()` directly. | `DefaultJobProviderManager.cs` | Step 2 |
| 18 | M | Layering | Core references EF Core with all three database providers and ASP.NET Core. Web references TickerQ directly. | csproj files | Step 1 |
| 19 | M | Persistence | `EnsureCreated()` on every store call. No migrations. Comma-joined list columns. Unused `JobPilotUserRoleAssignment`. | `Security/*Store.cs`, `JobPilotDbContext.cs` | Step 2 |
| 20 | M | UI | Tailwind classes without Tailwind, up to 30 inline styles per page, Fluent UI + `app.css` + inline styles mixed. | `Components/**` | Step 4 |
| 21 | M | Cleanup | `Counter`, `Weather`, `Home` template pages. Two overlapping sample hosts. Docs describe an API that doesn't exist. | `Pages/`, samples, `docs/guide/*` | Steps 1 and 5 |
| 22 | M | Quality | No tests and no CI. | — | Step 1 |
| 23 | M | Samples | Both samples create TickerQ tables with `EnsureCreated()`, so TickerQ schema changes crash them (`no such column: c.IsEnabled` after upgrading to 8.3.0). | `JobPilot.Example/Program.cs`, `TickerQ.Sample.WebAdmin/Program.cs` | Step 1 |

## 3. Target architecture

### 3.1 Solution layout

```
JobPilot.slnx
src/
  JobPilot.Abstractions/                 contracts, DTOs, status model (no EF, no ASP.NET)
  JobPilot.Core/                         services: IJobService, authorizer, identity, registry, live feed
  JobPilot.Storage.EntityFrameworkCore/  DbContext, stores
  JobPilot.Storage.Sqlite/               migrations for SQLite
  JobPilot.Storage.SqlServer/            migrations for SQL Server
  JobPilot.Storage.PostgreSql/           migrations for PostgreSQL
  JobPilot.TickerQ/                      TickerQ provider + AddTickerQ()/UseJobPilot wiring
  JobPilot.Web/                          Razor class library: UI kit, pages, REST API
samples/
  JobPilot.Sample.TickerQ/               one sample host (replaces JobPilot.Example and TickerQ.Sample.WebAdmin)
tests/
  JobPilot.Core.Tests/
  JobPilot.TickerQ.Tests/
  JobPilot.Web.Tests/
  JobPilot.Web.ComponentTests/
docs/                                    VitePress site
```

```mermaid
flowchart TB
  Host[Host ASP.NET Core app] --> Web
  subgraph Web["JobPilot.Web"]
    P[Pages and UI kit] --> S[Page state services]
    API[REST API /api/jobpilot/v1]
  end
  S --> JS
  API --> JS
  subgraph Core["JobPilot.Core"]
    JS[IJobService, secured] --> AZ[IJobPilotAuthorizer]
    JS --> REG[IJobProviderRegistry]
    ID[Identity: claims transformation, users, roles, keys]
  end
  REG --> TQ[JobPilot.TickerQ]
  TQ -.-> Future[Future providers]
  ID --> ST[JobPilot.Storage.*]
  TQ --> ABS[JobPilot.Abstractions]
  Core --> ABS
```

Rules:
- `JobPilot.Abstractions` holds contracts and DTOs only. A provider package depends only on it.
- `JobPilot.Core` has no EF reference. Stores are interfaces, implemented in the storage package.
- `JobPilot.Web` never references TickerQ. The TickerQ package owns its wiring: `services.AddJobPilot(...).AddTickerQ(...)` and `app.UseJobPilot()`.

### 3.2 Provider contract

Small root plus optional feature interfaces. TickerQ implements all of them; the UI hides whatever a provider doesn't support.

```csharp
public interface IJobProvider
{
    ProviderDescriptor Descriptor { get; }          // Key ("tickerq"), DisplayName, Version, Capabilities
    Task<ProviderHealth> GetHealthAsync(CancellationToken ct);
    TFeature? GetFeature<TFeature>() where TFeature : class;
}

[Flags] public enum ProviderCapabilities
{
    OneTimeJobs = 1, RecurringJobs = 2, PauseRecurring = 4, Chains = 8, CancelRunning = 16,
    HostControl = 32, Priority = 64, RetryIntervals = 128, Statistics = 256
}

public interface IFunctionCatalog   { Task<IReadOnlyList<FunctionInfo>> GetFunctionsAsync(CancellationToken ct); }
public interface IOneTimeJobs       { Query, Get, Create, Update, Delete(ids), Cancel, Retry }
public interface IRecurringJobs     { Query, Get, Create, Update, SetEnabled, Trigger, Delete, QueryRuns, DeleteRun, GetUpcoming }
public interface IChainJobs         { Query, Get, Create, Update, Trigger, Delete, GetRun }
public interface IJobStatistics     { GetSummary(TimeRange), GetTimeline(TimeRange, Bucket), GetUpcoming(int) }
public interface IHostController    { GetStatus, Start, Stop, Restart }
```

- All list methods take a `JobQuery` record (status, function, group, text, time range, sort, page, page size, allowed functions). Filtering, paging and counts run in the scheduler's database.
- **Status model:** `Scheduled, Queued, Running, Succeeded, Failed, Cancelled, Skipped`, plus `Paused` for recurring definitions. The adapter owns one mapping table, with a unit test.
- Providers are addressed by `Descriptor.Key`. An unknown key throws `ProviderNotFoundException` (API: 404).
- IDs are opaque strings above the adapter.

### 3.3 Request path and authorization

```mermaid
sequenceDiagram
  participant B as Browser (Blazor) / API client
  participant A as ASP.NET auth (cookie, OIDC, ApiKey scheme)
  participant T as Claims transformation
  participant J as IJobService (secured)
  participant Z as IJobPilotAuthorizer
  participant P as Provider feature
  B->>A: request
  A->>T: authenticated principal
  T->>T: resolve JobPilot user or key, role and group scope (cached ~60s)
  B->>J: e.g. DeleteJobs(provider, ids)
  J->>Z: can Delete on each job's function/group?
  Z-->>J: allow / deny
  J->>P: call only if allowed
  J-->>B: result, or 403 ProblemDetails / ForbiddenException
```

- **One gate.** Blazor pages and API endpoints both call `IJobService`, never providers directly.
- **Reads are filtered.** The service adds `AllowedFunctions` (from the user's job groups and role rules) to every `JobQuery`, so hidden jobs never leave the server.
- **Permissions:** `View, Run, Pause, Cancel, Edit, Delete, ControlHost, ManageAccess`.
- **Rules:** the first role rule whose function pattern matches decides. No match means no access. `ControlHost` and `ManageAccess` are role-level flags.
- **API:** `MapGroup("/api/jobpilot/v1").RequireAuthorization(JobPilotPolicies.Api)`. Cookie or `X-JobPilot-ApiKey` via a real `AuthenticationHandler`. Errors are RFC 7807 ProblemDetails. OpenAPI document generated.
- **Blazor pages:** `[Authorize(Policy = ...)]` on admin pages. Forbidden routes render the "No access" screen.
- **Host integration:** an optional `HostAuthorizationPolicy` lets the host add its own policy over the whole dashboard.

### 3.4 Identity and access model

| Entity | Key fields | Notes |
|---|---|---|
| `User` | Id, Username, DisplayName, Email, **Source** (Local, EntraId, Ldap, RemoteEndpoint), ExternalId, PasswordHash (local only), RoleId, GroupScope (All or group ids), IsEnabled, MustChangePassword, LastSeenAt, SecurityStamp | **Only admins create users** (D4 revised). External sign-in matches an existing user and never creates one. |
| `Role` | Id, Name, Description, IsBuiltIn, Rules[] (FunctionPattern, Permissions), CanControlHost, CanManageAccess | Built-in Admin, Manager, Operator, Viewer are seeded and can't be changed. (Identity-provider group matching was dropped: admins assign roles directly.) |
| `JobGroup` | Id, Name, Description, Color, Functions[] (code-defined or manual), IsCodeDefined | `[JobGroup]` scanning stays. TickerQ 8.3's `MapTickerGroup()` groups are also imported. |
| `ApiKey` | Id, Name, Prefix, Hash (SHA-256 of a 32-byte random secret), RoleId, GroupScope, CreatedBy, CreatedAt, ExpiresAt, LastUsedAt, RevokedAt | Shown once. Config-defined keys are hashed at startup and appear read-only. Keys can't have `ManageAccess`. |
| `UserPreference` | UserId, **Mode** (Light, Dark, System), **Scheme**, TimeZoneId, Clock, PageSize, LiveUpdates | Drives Settings → Appearance and Preferences. |

Sign-in:
- **Local (Basic):** `PasswordHasher<User>` (PBKDF2), lockout after 5 failures for 5 minutes, login rate limiting, antiforgery on the form. No config fallback account. When there are no users, `/setup` creates the first admin, optionally gated by a one-time token printed in the server log.
- **Remote endpoint, LDAP, Entra ID:** only verify identity. The person must already exist as a JobPilot user (matched by ExternalId, then email for Entra ID) and be enabled; otherwise sign-in is refused. There is no default role and no auto-provisioning.
- **Session:** the cookie carries identity only (user id, security stamp). Role and permissions are resolved per request (cached; invalidated when the security stamp changes), so role changes apply on the next request.

### 3.5 Persistence

- `JobPilotDbContext` and stores live in `JobPilot.Storage.EntityFrameworkCore`. Migrations live in the per-database packages (D6).
- Schema starts at a single `Initial` migration. There is no migration from the old tables (D3).
- `JobPilotStorageInitializer` applies migrations on startup when `Storage.AutoMigrate` is true (default), then seeds built-in roles.
- List-valued columns are JSON columns.
- The sample host uses TickerQ's own EF migrations for TickerQ tables, not `EnsureCreated()` (#23).

### 3.6 Live updates

- Decided in December 2026: open pages never read the database to stay current. This replaces the earlier design, a poller that compared change tokens.
- Providers report each change with the job's new state (`IJobChangeFeed`, `JobChange`). `JobChangeMonitor` groups changes for 250 ms and `JobPilot.Redis` passes them between servers.
- A page loads once, then applies the changes to what it holds (`src/JobPilot.Web/Live`), filtered by what its user may see. A lost message leaves a page wrong until it is reloaded.
- Job names and statuses go through Redis; arguments, results and error messages don't.
- The "Connection lost" banner replaces the default Blazor reconnect UI.

### 3.7 UI architecture

**Styling and themes (D1, D2, D7)**
- Fluent UI is removed (D1). Everything is built from our own kit.
- One `tokens.css` defines all colours as CSS custom properties, on two independent axes:
  - **Mode:** `data-mode="light|dark"` on `<html>`, with "Match system" resolved from `prefers-color-scheme`. It sets neutrals (backgrounds, surfaces, borders, text) and the status colours tuned for that mode.
  - **Colour scheme:** `data-scheme="amber|ocean|teal|violet|magenta|graphite|company"`. It sets only the accent tokens: `--jp-accent` (fills), `--jp-accent-text` (links, active icons), `--jp-on-accent` (text on fills) and `--jp-accent-rgb` (tinted backgrounds). Each has a light and a dark value.
  - **Status colours never change with the scheme.** Green is succeeded, red is failed, blue is running, in every scheme.
  - **Company scheme:** generated from `Appearance.BrandColor` in options. The light/dark variants and the on-accent text colour are computed so contrast rules hold. It only appears when a brand colour is configured.
- Admins set `Appearance.DefaultMode` and `Appearance.DefaultScheme`. Each user can change both in Settings → Appearance. The choice is stored in `UserPreference`, not the browser, so it follows them across devices.
- The server writes `data-mode` and `data-scheme` into the first HTML response, so there is no flash of the wrong theme.
- A unit test checks every scheme × mode pair: text ≥ 4.5:1, accent UI ≥ 3:1 against its background.
- Fonts: IBM Plex Sans and JetBrains Mono, self-hosted in `wwwroot`.
- No inline `style=` and no utility classes. Scoped `.razor.css` only for layout specific to one component.

**Components** (`JobPilot.Web/Components/Kit`)
- `JpButton`, `JpIconButton`, `JpBadge`, `JpChip`, `JpCard`, `JpStat`, `JpTable` (columns, selection, paging, empty and loading states), `JpDrawer`, `JpDialog`, `JpConfirm`, `JpSegmented`, `JpSwitch`, `JpField`, `JpCronInput` (presets and next-runs preview), `JpJsonEditor`, `JpTimeZonePicker`, `JpSchemePicker`, `JpEmptyState`, `JpPageHeader`, `JpMenu`/`JpPopover`, `JpToast`.
- Keyboard focus, `aria-*` and focus trapping are built into `JpDialog`, `JpDrawer` and `JpMenu`.

**Page state**
- Each page has a scoped state service (`JobsPageState` and so on) that holds the query, calls `IJobService`, and applies reported changes. Razor files only render.
- Filters, selected tab and open drawer live in the URL (`?status=failed&job=7f3c…`).
- Nav items and actions render only when the provider supports them and the user has permission. The provider switcher is hidden while TickerQ is the only provider.

**Screen map** (designs → routes, relative to `RoutePath`):

| Design artboard | Route |
|---|---|
| Overview | `/` |
| Jobs + detail drawer, New one-time job, Confirm delete | `/jobs`, `/jobs?job={id}`, `/jobs?new=1` |
| Recurring jobs, Recurring job history, New recurring job, Timeline | `/recurring`, `/recurring?job={id}`, `/recurring/timeline` |
| Chains, Chain editor | `/chains`, `/chains/{id}` |
| Users, Edit user, Add user | `/access/users` |
| Roles & permissions | `/access/roles` |
| Job groups | `/access/groups` |
| API keys, Create API key, Key created | `/access/api-keys` |
| Settings (Appearance, Preferences, Deployment) | `/settings` |
| Host menu, Time zone picker | top bar |
| First run (no jobs yet) | `/` when there are no functions or jobs |
| No access | forbidden routes |
| Connection lost banner | layout |
| Sign in (with error state), First-run admin setup | `/login`, `/setup` |
| Phone layouts | same routes, below 768 px |
| Colour schemes page | reference for `tokens.css`; not a route |
| Custom pages (`Options.CustomPages`) | host routes inside the shell |

### 3.8 Time handling

- Stored and transported in UTC (`DateTimeOffset` in DTOs).
- Display time zone: user preference, then `Options.TimeZoneId`, then browser. One `JobPilotTimeService` formats everything.
- Recurring schedules carry a time zone when TickerQ supports it, otherwise UTC, and the form says which. Next-run previews use the same cron library as TickerQ.

### 3.9 Testing and CI

| Project | Covers |
|---|---|
| `JobPilot.Core.Tests` (xUnit) | Authorizer rules, query filtering, role resolution from claims, API key hashing, theme contrast check. |
| `JobPilot.TickerQ.Tests` | Provider against TickerQ on SQLite: create, list, filter, page, pause, trigger, cancel, chains, status mapping, statistics. |
| `JobPilot.Web.Tests` | `WebApplicationFactory` integration: every API endpoint returns 401 anonymous and 403 without permission; lockout; `/setup` only when there are no users. |
| `JobPilot.Web.ComponentTests` (bUnit) | Kit components and page states (empty, loading, error). |

GitHub Actions on PRs to `main`: build with warnings as errors, `dotnet test`, `npm run docs:build`, and a grep that fails on `style="` in `.razor` files.

### 3.10 TickerQ and .NET versions (D8)

TickerQ ships one release line per .NET version: 8.x targets net8.0, 9.x net9.0, 10.x net10.0. As of 2026-09-26:

| Line | Latest | Released | Notes |
|---|---|---|---|
| 8.x | **8.3.0** | 2026-04-13 | Matches 10.3.0: `IsEnabled`, `ITickerQueryable`, `maxConcurrency`, `MapTicker`/`MapTickerGroup`, `SkipStaleCronOccurrencesOnStartup`. |
| 10.x | 10.4.0 | 2026-05-12 | Adds cron recovery time fix, dashboard fixes, `TickerFunctionContext.ParentId`. Not ported to 8.x yet. |

- **Now:** stay on .NET 8 with TickerQ **8.3.0** (already bumped in `Directory.Packages.props`). Step 1 keeps it on the newest 8.x release, and we recheck NuGet at the start of each step.
- **Soon:** move to .NET 10 right after Step 5 (or earlier if you prefer). Checklist:
  1. `TargetFramework` → `net10.0` in `Directory.Build.props`.
  2. TickerQ packages → latest 10.x; `Microsoft.*` and EF Core packages → 10.x; Npgsql → 10.x.
  3. Regenerate storage migrations only if EF 10 reports model differences.
  4. Run the full test suite; update CI images to the .NET 10 SDK.
- To keep that move small, the code avoids APIs removed or changed in .NET 10, and CI also runs a non-blocking build with the .NET 10 SDK.

## 4. The 5 steps

Each step is its own PR (or a small stack) off `main`, with tests.

### Step 1: Fresh foundation (S–M)
- Create the solution layout from §3.1: empty projects, project references, `Directory.Build.props` and central package versions (TickerQ 8.3.0).
- Delete what the new design replaces:
  - `JobPilot.Web` pages, dialogs, layout, `app.css`, `theme.js` and the Fluent UI packages.
  - `JobPilot.Core/Security/*` and the current manager.
  - The current TickerQ adapter.
  - `JobPilot.Example` and `TickerQ.Sample.WebAdmin`, and their `.db` files.
- Keep and move only what carries over: the `[JobGroup]` attribute and scanner, the cron/time helpers, and the remote-endpoint JSON-path helpers (with tests).
- New `samples/JobPilot.Sample.TickerQ` with TickerQ 8.3.0 using EF migrations (#23), a few sample functions with job groups, and a placeholder page.
- Test projects, GitHub Actions workflow, `.gitignore` for `*.db`, `*.db-shm`, `*.db-wal`.
- **Done when:** `dotnet build` and `dotnet test` pass in CI, and the sample starts on a fresh database and runs its sample jobs.

### Step 2: Core, security and storage (L)
- Abstractions: provider contract, feature interfaces, `JobQuery`, status model, DTOs (§3.2).
- Core: `IJobProviderRegistry`, `IJobService`, `IJobPilotAuthorizer`, identity services, claims transformation, API key authentication handler, change-token live feed (§3.3, §3.4, §3.6).
- Storage: DbContext, stores, `Initial` migrations for SQLite, SQL Server and PostgreSQL, seeding of built-in roles and the default appearance (§3.5).
- Sign-in: local with lockout, rate limiting and antiforgery; `/setup`; remote endpoint; LDAP; Entra ID. Default role Viewer.
- REST API `/api/jobpilot/v1` with authorization on every endpoint, ProblemDetails and OpenAPI.
- **Done when:** #1–#9, #13 (model), #17 and #19 are closed, and integration tests prove every endpoint's 401/403 behaviour.

### Step 3: TickerQ provider (M)
- Implement every feature interface on `ITickerQueryable<T>` (`TimeTickersQuery()`, `CronTickersQuery()`, `CronTickerOccurrencesQuery()`), so filtering, paging and counts run in SQL.
- Pause and resume with the native `CronTickerEntity.IsEnabled`.
- Cancel a running job via `TickerCancellationTokenManager` and mark it Cancelled; delete stays separate.
- Chains: get, update (replace pending children), trigger (clone and run now), correct paging.
- Pass through Priority, RetryIntervals and job group; time zones where TickerQ supports them, otherwise UTC and say so.
- Function catalog: `[TickerFunction]` plus `MapTicker`/`MapTickerGroup` registrations, with `maxConcurrency` shown as read-only info.
- `IJobStatistics` with grouped counts in SQL; `IHostController` on `ITickerQHostScheduler`.
- **Done when:** #10–#14 are closed and the provider tests pass on SQLite.

### Step 4: UI (L)
1. `tokens.css` with modes and colour schemes (§3.7), fonts, and the Kit components, each with bUnit tests and a dev-only `/_kit` gallery page.
2. Shell: top bar (host menu, time zone, account), nav filtered by capability and permission, connection-lost banner, No access page, theme attributes rendered server-side.
3. Pages in this order: Overview, Jobs, Recurring (list, history, timeline, form), Chains, Users, Roles, Job groups, API keys, Settings (Appearance with the scheme picker, Preferences, Deployment), Sign in, Setup, empty states, phone layouts.
- **Done when:** #15, #16 and #20 are closed; every design artboard has a matching route or component; all 7 schemes work in light and dark and pass the contrast test; keyboard-only use works through dialogs and drawers; CI finds no inline styles.

### Step 5: Docs, sample and packaging (S)
- Rewrite `docs/guide/*`: getting started, TickerQ setup (including migrations), security and sign-in modes, appearance and branding options, API reference from OpenAPI.
- Finish the sample host: all sign-in modes switchable by config, seeded demo data.
- NuGet metadata, SourceLink, README, CHANGELOG, icon.
- **Done when:** a new user can follow the docs from `dotnet new web` to a working dashboard, and packages build in CI.

**Then:** move to .NET 10 using the checklist in §3.10.

## 5. Rough size

| Step | Size | Can overlap with |
|---|---|---|
| 1 Fresh foundation | S–M (3–4 days) | — |
| 2 Core, security, storage | L (2–3 weeks) | Step 4.1 (kit components) |
| 3 TickerQ provider | M (1–1.5 weeks) | Step 4.1–4.2 |
| 4 UI | L (3–4 weeks) | — |
| 5 Docs, sample, packaging | S (3–4 days) | — |
| .NET 10 move | S (1–2 days) | — |

Relative sizes for one developer working with Claude Code; not commitments.

## 6. Decisions

| # | Decision | Outcome |
|---|---|---|
| D1 | Fluent UI | **Drop it.** Own kit only. |
| D2 | Visual direction | **Approved, with per-user colour schemes:** 6 built-in schemes plus an optional Company scheme, each in light and dark (§3.7). |
| D3 | Compatibility | **Fresh start.** Not in production, so no migration, no API alias. Delete what doesn't fit. Keep TickerQ on the latest release. |
| D4 | Default role for new external users | **Revised: none.** Only admins can give access; external users are never created automatically. |
| D5 | TickerQ pause | **Native `IsEnabled`** (TickerQ 8.2.0+). |
| D6 | Storage packages | **Separate** per database. |
| D7 | Light theme | **Same release** as dark. |
| D8 | .NET version | **Revised: support .NET 8, 9 and 10 side by side** (multi-targeting, TickerQ 8.3/9.3/10.4), and add .NET 11 when available. |
| — | Scope | **TickerQ only.** Quartz.NET and Hangfire later. |

## 7. Risks and open questions

- **.NET 8 end of support is 10 Nov 2026.** Steps 1–5 are likely to run past that date, so the .NET 10 move may need to happen mid-way. It's cheap if done between steps; the §3.10 checklist is kept short on purpose.
- **TickerQ 8.x lags 10.x.** 10.4.0 fixes (cron recovery time, `ParentId`) aren't in 8.x yet. If a Step 3 bug depends on them, that's a reason to move to .NET 10 earlier.
- **TickerQ internals:** cancelling a running job, and whether TickerQ can push change notifications, need confirming early in Step 3.
- **Blazor Server scale:** the change-token approach keeps polling to one cheap query per provider, not per user.
- **Not designed yet:** an audit log (who paused, deleted or triggered what). Candidate for after Step 5.

## 8. Implementation status (2026-09-26)

All five steps were built in one pass. **As of 2026-09-26 the rebuild is still uncommitted on the local `feat_RBAC` working tree**; `origin/main` and `origin/feat_RBAC` still hold the old code.

| Step | Status | Notes |
|---|---|---|
| 1 Foundation | Done | New layout under `src/`, `samples/`, `tests/`; old projects deleted; one sample host using TickerQ EF migrations; CI workflow. |
| 2 Core, security, storage | Done | Secured `JobService`, identity (local, Entra ID, real LDAP bind, remote endpoint), lockout, setup, API keys (hashed), storage for SQLite/SQL Server/PostgreSQL with `Initial` migrations, REST API v1. |
| 3 TickerQ provider | Done | All feature interfaces on `ITickerQueryable`; native pause; run-now and stop; chains (max 3 steps). |
| 4 UI | Done | Token-based kit, 7 schemes × light/dark (contrast-tested), all designed pages, phone layout. |
| 5 Docs, sample, packaging | Mostly done | Docs rewritten, README, sample. NuGet publishing, SourceLink and CHANGELOG not set up yet. |

Tests: 35 core, 20 web integration (real TickerQ), 32 component/contrast. All pass.

### Findings during implementation

- **TickerQ runs a job with the cancellation token passed to `AddAsync`.** Passing an HTTP request's token left "run now" jobs stuck in Running. The provider now passes `CancellationToken.None` for anything that can start a job.
- **Run now for recurring jobs** must claim the new occurrence and hand it to TickerQ's dispatcher (as TickerQ's own dashboard does); inserting it alone waits for the scheduler loop.
- **The old LDAP check accepted any password.** Replaced with a real LDAP bind that refuses empty passwords.
- **TickerQ limits:** priority and max concurrency are per function (shown read-only), schedules use one scheduler-wide time zone, per-attempt errors aren't stored (only the last), stop only works on the node running the job, and chains go 3 levels deep.
- Light-mode Teal and Amber accents were darkened to pass contrast checks.

### Follow-ups

- Package publishing: NuGet metadata per package, SourceLink, CHANGELOG, icon.
- ~~Move to .NET 10~~ Done differently (D8 revised): JobPilot multi-targets net8.0, net9.0 and net10.0 with the matching TickerQ line (8.3.0, 9.3.0, 10.4.0). Add net11.0 when .NET 11 and TickerQ 11 ship (one block in Directory.Packages.props + the TFM list). Drop net8.0/net9.0 when they're out of support and no one needs them.
- Optional: a persistent audit log (changes are currently written to the application log).

## 9. Quartz.NET, Hangfire and open source (2026-12-28)

This replaces the "TickerQ only" scope above.

- Providers for Quartz.NET 3.x and Hangfire 1.8, each with a sample and tests. Quartz has no run history, so JobPilot records it in `jp_runs`.
- TickerQ 8.5, 9.5, 10.5 and later are commercial, so the TickerQ provider became `JobPilot.OpenTicker`, for the open source fork. This replaces the "add TickerQ 11" follow-up.
- LICENSE (MIT), CONTRIBUTING and SECURITY added.
- Fixed: the dashboard was blank on .NET 10 because `blazor.web.js` was missing from the host.

Follow-ups:

- OpenTicker reports changes from 1.0.0-preview.2 on. `JobPilot.OpenTicker` still has to implement `IJobChangeFeed` with it.
- A scheduler switcher for hosts that run more than one. The API already takes `?provider=`; the dashboard uses the first one. It needs a mockup and approval first.
- `release.yml` publishes the packages to nuget.org when a `v*` tag is pushed. A CHANGELOG is still open.
