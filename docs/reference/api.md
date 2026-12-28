# REST API

Base path: `{RoutePath}/api/v1` (default `/jobpilot/api/v1`).

**Authentication:** a signed-in dashboard session, or an API key in `X-JobPilot-ApiKey`. Every endpoint applies the caller's role and job groups, exactly like the dashboard: lists only contain visible jobs, and actions need the matching permission.

**Errors** use [RFC 9457 problem details](https://www.rfc-editor.org/rfc/rfc9457): `401` not signed in, `403` not allowed, `404` not found (or not visible to you), `400` invalid input (with a readable `detail`), `501` not supported by the scheduler.

**JSON**: camelCase, enums as strings (`"Failed"`), times in ISO 8601 UTC. Every endpoint also accepts `?provider=openticker`.

## Me and metadata

| Method | Path | Returns |
|---|---|---|
| GET | `/me` | Who you are: role, groups, whether you can manage access or control the host. |
| GET | `/providers` | Installed schedulers and their capabilities. |
| GET | `/functions` | Functions you can see, with priority, max concurrency and request type. |

## Statistics

| Method | Path | Notes |
|---|---|---|
| GET | `/stats/summary?hours=24` | Counts by status, longest running, runs due in the next hour. |
| GET | `/stats/timeline?days=14&timeZone=Asia/Kolkata` | Succeeded, failed and cancelled per day. |
| GET | `/stats/upcoming?count=10` | Next runs, one-time and recurring. |
| GET | `/stats/running` | Jobs running now. |
| GET | `/stats/failures?count=10` | Most recent failures. |

## One-time jobs

| Method | Path | Permission |
|---|---|---|
| GET | `/jobs?status=Failed&search=&from=&to=&page=1&pageSize=25` | View |
| GET | `/jobs/{id}` | View |
| POST | `/jobs` | Edit |
| PUT | `/jobs/{id}` (only jobs that haven't started) | Edit |
| DELETE | `/jobs/{id}` | Delete |
| POST | `/jobs/delete` with `{ "ids": [...] }` | Delete |
| POST | `/jobs/{id}/cancel` | Stop |
| POST | `/jobs/{id}/retry` (runs a copy now) | Run |

```json
{
  "function": "Invoice.Generate",
  "description": "Re-issue September invoice",
  "runAt": "2026-09-26T12:30:00Z",
  "argumentsJson": "{\"customerId\":\"ACME-001\"}",
  "retries": 2,
  "retryIntervalsSeconds": [30, 120]
}
```

Leave out `runAt` to run now.

## Recurring jobs

| Method | Path | Permission |
|---|---|---|
| GET | `/recurring?search=&enabled=true&page=1&pageSize=25` | View |
| GET | `/recurring/{id}` | View |
| POST | `/recurring` | Edit |
| PUT | `/recurring/{id}` | Edit (and Pause if `isEnabled` changes) |
| POST | `/recurring/{id}/pause`, `/recurring/{id}/resume` | Pause |
| POST | `/recurring/{id}/trigger` | Run |
| DELETE | `/recurring/{id}` | Delete |
| GET | `/recurring/{id}/runs?status=&page=&pageSize=` | View |
| DELETE | `/recurring/runs/{runId}` | Delete |

```json
{ "function": "Reports.Nightly", "cron": "0 0 2 * * *", "description": "Nightly report", "isEnabled": true }
```

## Chains

| Method | Path | Permission (on every step's function) |
|---|---|---|
| GET | `/chains`, `/chains/{id}` | View |
| POST | `/chains` | Edit |
| PUT | `/chains/{id}` (only chains that haven't started) | Edit |
| POST | `/chains/{id}/trigger` (runs a new copy) | Run |
| DELETE | `/chains/{id}` | Delete |

## Scheduler host

| Method | Path | Permission |
|---|---|---|
| GET | `/host` | any signed-in caller |
| POST | `/host/Start`, `/host/Stop`, `/host/Restart` | role with host control |
