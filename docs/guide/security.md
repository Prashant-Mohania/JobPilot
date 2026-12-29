# Sign-in and security

## Who can get in

**Only people an admin has added.** That's true for every sign-in method. Microsoft Entra ID, LDAP and your own login endpoint only prove who someone is; JobPilot then looks them up in its user list. If they aren't there, or an admin turned off their access, they're refused with "Your account doesn't have access to JobPilot. Ask an admin to add you."

Nothing is created automatically: no default admin account, no config fallback password, no auto-provisioned SSO users.

## Sign-in methods

Each user has one sign-in method, chosen when an admin adds them.

| Method | How it works | Setup |
|---|---|---|
| **JobPilot password** | Password stored as a PBKDF2 hash. New users get a temporary password and must choose their own (12+ characters) at first sign-in. | On by default (`PasswordSignInEnabled`). |
| **Microsoft Entra ID** | "Continue with Microsoft" button (OpenID Connect). The user is matched by object id, or by email the first time, then linked. | `Authentication:EntraId` with `Enabled`, `TenantId`, `ClientId`, `ClientSecret`. Register `https://your-site{RoutePath}/signin-oidc` as the redirect URI. |
| **LDAP** | Password checked with an LDAP bind. Empty passwords are always refused. | `Authentication:Ldap` with `Enabled`, `Server`, `Port`, `UseSsl`, `BindFormat` (for example `{username}@company.local`). |
| **Your login endpoint** | JobPilot posts the username and password to your URL; a 2xx answer (and a truthy `SuccessJsonPath`, if set) means valid. | `Authentication:RemoteEndpoint` with `Enabled`, `LoginUrl`, field names, optional headers and body. |

After 5 wrong passwords in a row an account is locked for 5 minutes (`Authentication:Lockout`). The sign-in form is protected against cross-site request forgery, and error messages don't reveal whether a username exists.

## Sessions

The session cookie (`JobPilot.Session`, HTTP-only, scoped to `RoutePath`) holds only who you are. Permissions are looked up on every request (cached for up to 30 s), so when an admin changes someone's role, groups or access, it applies within a minute. Open dashboards on the same server follow at once, and so do those on other servers if they are connected through [Redis](./several-servers). Without Redis, a dashboard left open on another server keeps showing what it showed before until its user does something or reloads it. Changing a user signs out their existing sessions.

JobPilot uses its own named authentication schemes, so it doesn't change how the rest of your app signs people in.

## Roles

A role is an ordered list of rules. Each rule is a function pattern (`*` any text, `?` one character) and the actions it allows: **View, Run, Pause, Stop, Edit, Delete**. For each function, the first matching rule decides; no match means the function is invisible.

| Built-in role | Can |
|---|---|
| Admin | Everything, including users, roles, job groups and API keys. |
| Manager | Everything with jobs, plus starting and stopping the scheduler host. |
| Operator | View, run, pause and stop jobs. |
| Viewer | View only. |

Built-in roles can't be changed. Create your own, for example "Finance team" with `Payment.*: View, Run, Pause` then `*: View`.

## Job groups

Groups collect functions. Declare them in code with `[JobGroup("grp_finance", "Finance & Invoicing")]`, or create them in **Access → Job groups**. Each user and API key sees either all groups or a chosen set. Jobs of functions outside those groups are hidden everywhere, including API results. Functions in no group are visible only to people with all groups. Admins always see everything.

## API keys

Scripts and CI use API keys in the `X-JobPilot-ApiKey` header. Keys:

- are shown once when created; JobPilot stores only a SHA-256 hash and the first few characters,
- have a role and job groups like users, but can never have a role that manages access,
- can expire and can be revoked instantly,
- can also be defined in configuration (`Authentication:ApiKeys`, at least 24 characters). Those show as read-only in the dashboard.

## Audit

Every change (create, edit, pause, run, delete, host control, access changes) is written to the application log with who did it, for example `User Ada paused recurring job 1f3c… (Payment.Process)`.
