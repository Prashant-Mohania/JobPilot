# JobPilot.Web Template Migration Plan

## Status
- Legacy web app backup created at: `Backups/JobPilot.Web_20260307_1709`
- New template baseline project: `JobPilot.Web.Template`
- Latest compile validation: `artifacts/verify-final` ✅

## Phase 1: Shell and Routing ✅
1. Copy route structure (`/jobpilot`, `/time-tickers`, `/cron-tickers`, `/chain-tickers`, `/settings`)
2. Port Fluent template shell layout
3. Keep native `FluentToastProvider` and `FluentDialogProvider`

## Phase 2: Core Services ✅
1. Add JobPilot abstractions/core references
2. Add manager/service injections
3. Wire provider (TickerQ) and operational store

## Phase 3: Pages (one by one) ✅
1. Dashboard ✅
2. Time Tickers ✅
3. Cron Tickers ✅
4. Chain Tickers ✅
5. Settings ✅

## Phase 4: Dialogs and Forms ✅
1. Time ticker dialog ✅
2. Cron ticker dialog ✅
3. Chain ticker dialog ✅
4. History/log dialogs ✅

## Phase 5: Styling ✅
1. Start from template CSS only ✅
2. Re-introduce custom style tokens gradually ✅
3. Keep overrides scoped per page/component ✅

## Phase 6: Host Switch ✅
1. Point sample host to new template project ✅
2. Verify build and routing against sample host ✅
3. Remove/retire legacy web project only after sign-off ⏳
