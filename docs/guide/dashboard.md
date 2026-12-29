# Using the dashboard

Open `{RoutePath}` (default `/jobpilot`) and sign in.

## Pages

| Page | What it's for |
|---|---|
| **Overview** | Succeeded, failed, running and due-soon counts for the last 24 hours, 7 or 14 days; runs per day; what's next; recent failures with Retry; and running jobs with Stop. |
| **Jobs** | One-time jobs. Filter by status, function or text; select several to retry, stop or delete; click a row for details (arguments, error and stack trace, retries). **New job** runs a function now or at a set time. |
| **Recurring** | Schedules, pause switches, run now, history and timeline. See [Recurring jobs](./recurring-jobs). |
| **Chains** | Multi-step pipelines. See [Chains](./chain-jobs). |
| **Access** (admins) | Users, roles, job groups and API keys. See [Sign-in and security](./security). |
| **Settings** | Your appearance and preferences, and (for admins) a read-only summary of the deployment. |

Menu items and buttons only appear when your role allows them and the scheduler supports them. Filters and open panels are part of the address, so you can share a link to a specific job.

The top bar shows the scheduler host's status; people whose role allows it can stop, start or restart it there. Press **Ctrl K** to search jobs from anywhere.

## Appearance

In **Settings → Appearance** each person picks:

- **Mode**: light, dark, or match the system.
- **Colour scheme**: Amber, Ocean, Teal, Violet, Magenta, Graphite, or Company (your brand colour, if an admin set `Appearance:BrandColor`).

Schemes change buttons, links and highlights. Status colours (green succeeded, red failed, blue running) stay the same in every scheme. Every scheme meets WCAG AA contrast in both modes.

Time zone, 12- or 24-hour clock, rows per page and live updates are in **Settings → Preferences** and saved to your account.

## Live updates

With live updates on, pages refresh by themselves (at most every 2 seconds) when jobs change. Quartz.NET and Hangfire tell JobPilot about changes as they happen; OpenTicker is checked every 3 seconds. If jobs run on other servers, see [Several servers](./several-servers). If the connection drops, a banner says so and reconnects automatically.

## Phones

The dashboard works on small screens: the menu slides in from the left, tables drop less important columns, and panels take the full width.
