# Chain Jobs

Chain jobs allow you to define a sequence of tasks that execute one after another. This is perfect for creating complex workflows where the output of one job is used by the next.

![Chain Jobs](/images/chain_jobs.webp)

## Defining a Sequence

You can define a chain of jobs using the `ChainJobRequest`. This request defines a root job and a set of ordered steps.

```csharp
await jobManager.CreateChainJobAsync("TickerQ", new ChainJobRequest
{
    Name = "OnboardingWorkflow",
    Description = "A complete user onboarding sequence",
    BaseFunctionName = "CreateUserInDB",
    Steps = new List<ChainJobStep>
    {
        new ChainJobStep { FunctionName = "SendWelcomeEmail", Order = 1 },
        new ChainJobStep { FunctionName = "ProvisionWorkspace", Order = 2 },
        new ChainJobStep { FunctionName = "AssignInitialPermissions", Order = 3 }
    }
});
```

### How Chaining Works

1. **Root Job**: The base job executes first.
2. **Success Trigger**: Once the root job succeeds, the next step in the sequence is automatically enqueued.
3. **Failure Handling**: If any step fails, the chain stops, allowing you to manually intervene and retry the specific failed step.

## Visualizing Pipelines

The **Chain Jobs** tab in the JobPilot dashboard provides a visual representation of your job sequences. You can see:

- **Depth**: How far along the chain the execution has reached.
- **Total Services**: The total number of steps in the chain.
- **Node Status**: Each step is color-coded based on its execution status (Succeeded, Failed, or Pending).

## Manual Triggers

You can trigger the entire chain from the dashboard or by name using the `IJobProviderManager`.

```csharp
await jobManager.TriggerChainJobAsync("TickerQ", "OnboardingWorkflow");
```

## Benefits of Chaining

- **Loose Coupling**: Each step can be developed and tested independently.
- **Improved Monitoring**: Easily see exactly where a complex process has failed.
- **Automatic Transitions**: No need to manually manage dependencies between jobs.
