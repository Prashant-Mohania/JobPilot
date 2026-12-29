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

With live updates on, open pages change as jobs do. A page reads the database when you open or reload it and when you do something on it. After that the scheduler's own messages keep its numbers and rows current, so an open page doesn't load your database, however many people watch.

Some things only change when you reload the page:

- Runs that become older than the range you chose on the Overview stay in its totals.
- After the connection to Redis or to your browser was lost, a page can miss changes.
- Changes made in the scheduler's storage directly, and recurring Hangfire jobs that your code adds or edits, aren't reported to JobPilot.

If jobs run on other servers, connect them as described in [Several servers](./several-servers). If the connection to your browser drops, a banner says so and reconnects automatically.

## Phones

The dashboard works on small screens: the menu slides in from the left, tables drop less important columns, and panels take the full width.
