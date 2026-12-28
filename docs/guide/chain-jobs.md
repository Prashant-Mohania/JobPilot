# Chains

A chain runs functions one after another. Each step after the first runs depending on how the step before it ended:

| Condition | Runs when the previous step… |
|---|---|
| If it succeeds | succeeded |
| If it fails | failed |
| If it's cancelled | was cancelled |
| If it fails or is cancelled | failed or was cancelled |
| Whatever happens | finished in any way |

Steps whose condition isn't met are marked **Skipped**, and so are the steps after them.

With OpenTicker a chain has **at most 3 steps**.

## In the dashboard

**Chains** lists your chains; select one to see each step, its condition, status, duration and error. **New chain** opens the editor: name, when to start, and up to 3 steps with optional JSON arguments each. **Run chain** starts a fresh copy of a chain, and chains that haven't started yet can be edited.

## From the API

```bash
curl -X POST https://your-site/jobpilot/api/v1/chains \
  -H "X-JobPilot-ApiKey: $KEY" -H "Content-Type: application/json" \
  -d '{
        "name": "Month-end billing",
        "rootFunction": "Invoice.Generate",
        "steps": [
          { "function": "Payment.Process", "condition": "OnSuccess" },
          { "function": "System.Cleanup",  "condition": "Always" }
        ]
      }'
```
