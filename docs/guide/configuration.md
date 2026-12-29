# Configuration

JobPilot reads the `JobPilot` section of configuration. You can also change options in code:

```csharp
builder.Services.AddJobPilot(builder.Configuration, options =>
{
    options.AdditionalAssemblies.Add(typeof(MyReportsPage).Assembly);
});
```

## Full example

```json
{
  "JobPilot": {
    "RoutePath": "/jobpilot",
    "TimeZoneId": "India Standard Time",
    "Branding": {
      "Title": "Chronos",
      "Subtitle": "Scheduling",
      "LogoUrl": "/img/logo.svg"
    },
    "Appearance": {
      "DefaultMode": "dark",
      "DefaultScheme": "amber",
      "BrandColor": "#84CC16"
    },
    "Authentication": {
      "PasswordSignInEnabled": true,
      "SessionLifetime": "08:00:00",
      "RequireSetupToken": false,
      "Lockout": { "MaxFailedAttempts": 5, "Duration": "00:05:00" },
      "EntraId": { "Enabled": false, "TenantId": "", "ClientId": "", "ClientSecret": "" },
      "Ldap": { "Enabled": false, "Server": "dc01.company.local", "Port": 636, "UseSsl": true, "BindFormat": "{username}@company.local" },
      "RemoteEndpoint": { "Enabled": false, "LoginUrl": "https://auth.company.com/login", "SuccessJsonPath": "ok" },
      "ApiKeys": [
        { "Name": "Legacy cron runner", "Key": "<at least 24 random characters>", "Role": "operator", "JobGroups": [ "grp_system" ] }
      ]
    },
    "LiveUpdates": { "Enabled": true, "PollInterval": "00:00:03", "SafetyCheckInterval": "00:00:30" },
    "Storage": { "AutoMigrate": true, "KeepRunHistoryDays": 30 },
    "CustomPages": [
      { "Title": "Business analytics", "Route": "analytics", "Icon": "chart", "AdminOnly": true }
    ]
  }
}
```

## Options

| Option | Default | What it does |
|---|---|---|
| `RoutePath` | `/jobpilot` | Where the dashboard lives. The API is under `{RoutePath}/api/v1`. |
| `TimeZoneId` | server's zone | Default display time zone. Each person can pick their own. |
| `Branding.Title`, `Subtitle`, `LogoUrl` | `JobPilot` | Shown in the top bar and on sign-in pages. |
| `Appearance.DefaultMode` | `dark` | `dark`, `light` or `system` for people who haven't chosen. |
| `Appearance.DefaultScheme` | `amber` | `amber`, `ocean`, `teal`, `violet`, `magenta`, `graphite` or `company`. |
| `Appearance.BrandColor` | none | Hex colour for the **Company** scheme. The scheme appears only when set. JobPilot adjusts it for readable text in both modes. |
| `Authentication.*` | | See [Sign-in and security](./security). |
| `LiveUpdates.Enabled` | `true` | Refresh open pages when jobs change. Pages refresh at most every 2 s. |
| `LiveUpdates.PollInterval` | 3 s | How often JobPilot checks a scheduler that can't report its own changes, such as OpenTicker for now. No checks run while nobody has the dashboard open. |
| `LiveUpdates.SafetyCheckInterval` | 30 s | How often JobPilot checks a scheduler that does report them (Quartz.NET and Hangfire), to catch changes made elsewhere. With jobs on [other servers](./several-servers) and no Redis, this is how late an update can be. |
| `Storage.AutoMigrate` | `true` | Apply JobPilot's database migrations on startup. When off, pending migrations are logged. |
| `Storage.KeepRunHistoryDays` | `30` | How long JobPilot keeps the run history it records itself, which is only for Quartz.NET. OpenTicker and Hangfire keep their own. |
| `CustomPages` | none | Extra nav links to your own Razor pages (`@page "/analytics"`) rendered inside the dashboard. Add their assembly to `AdditionalAssemblies`. |

## Custom pages

Custom pages are ordinary routable Razor components. Put `@attribute [Authorize(Policy = JobPilotAuth.Policy)]` on them (or `JobPilotAuth.AdminPolicy` for admins only) so they follow JobPilot's sign-in. Inject `JobService` to read jobs with the current user's permissions applied.
