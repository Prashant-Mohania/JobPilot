using JobPilot.Abstractions.Models;
using JobPilot.Abstractions.Providers;
using JobPilot.Core.Managers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace JobPilot.Web.Endpoints;

public static class JobPilotApiEndpointExtensions
{
    public static IEndpointRouteBuilder MapJobPilotApi(this IEndpointRouteBuilder app, string prefix = "/api/jobpilot")
    {
        var group = app.MapGroup(prefix).WithTags("JobPilot");

        group.MapGet("/providers", (IJobProviderManager manager) =>
            Results.Ok(manager.GetProviders().Select(provider => new { provider.DisplayName, provider.IsConfigured })));

        group.MapGet("/functions", async (IJobProviderManager manager, string? provider, CancellationToken ct) =>
            Results.Ok(await manager.GetAvailableFunctionsAsync(provider, ct)));

        group.MapGet("/jobs", async (IJobProviderManager manager, string? provider, int? status, int page, int pageSize, CancellationToken ct) =>
        {
            JobStatus? jobStatus = status.HasValue ? (JobStatus)status.Value : null;
            return Results.Ok(await manager.GetJobsAsync(provider, jobStatus, page < 1 ? 1 : page, pageSize < 1 ? 10 : pageSize, ct));
        });

        group.MapPost("/jobs", async (IJobProviderManager manager, CreateJobBody body, CancellationToken ct) =>
        {
            var id = await manager.CreateJobAsync(body.Provider ?? string.Empty, body.Request, ct);
            return Results.Created($"{prefix}/jobs/{id}", new { Id = id });
        });

        group.MapPut("/jobs/{id}", async (IJobProviderManager manager, string id, UpdateJobBody body, CancellationToken ct) =>
        {
            await manager.UpdateJobAsync(body.Provider, id, body.Request, ct);
            return Results.NoContent();
        });

        group.MapDelete("/jobs/{id}", async (IJobProviderManager manager, string id, string provider, CancellationToken ct) =>
        {
            await manager.DeleteJobAsync(provider, id, ct);
            return Results.NoContent();
        });

        group.MapGet("/recurring-jobs", async (IJobProviderManager manager, string? provider, int page, int pageSize, CancellationToken ct) =>
            Results.Ok(await manager.GetRecurringJobsAsync(provider, page < 1 ? 1 : page, pageSize < 1 ? 10 : pageSize, ct)));

        group.MapPost("/recurring-jobs", async (IJobProviderManager manager, CreateRecurringJobBody body, CancellationToken ct) =>
        {
            var id = await manager.CreateRecurringJobAsync(body.Provider ?? string.Empty, body.Request, ct);
            return Results.Created($"{prefix}/recurring-jobs/{id}", new { Id = id });
        });

        group.MapPut("/recurring-jobs/{id}", async (IJobProviderManager manager, string id, UpdateRecurringJobBody body, CancellationToken ct) =>
        {
            await manager.UpdateRecurringJobAsync(body.Provider, id, body.Request, ct);
            return Results.NoContent();
        });

        group.MapPost("/recurring-jobs/{id}/trigger", async (IJobProviderManager manager, string id, string provider, CancellationToken ct) =>
        {
            await manager.TriggerRecurringJobAsync(provider, id, ct);
            return Results.Ok(new { Triggered = true });
        });

        group.MapDelete("/recurring-jobs/{id}", async (IJobProviderManager manager, string id, string provider, CancellationToken ct) =>
        {
            await manager.DeleteRecurringJobAsync(provider, id, ct);
            return Results.NoContent();
        });

        group.MapGet("/chain-jobs", async (IJobProviderManager manager, string? provider, int page, int pageSize, CancellationToken ct) =>
            Results.Ok(await manager.GetChainJobsAsync(provider, page < 1 ? 1 : page, pageSize < 1 ? 10 : pageSize, ct)));

        group.MapPost("/chain-jobs", async (IJobProviderManager manager, CreateChainJobBody body, CancellationToken ct) =>
        {
            var id = await manager.CreateChainJobAsync(body.Provider ?? string.Empty, body.Request, ct);
            return Results.Created($"{prefix}/chain-jobs/{id}", new { Id = id });
        });

        group.MapPut("/chain-jobs/{id}", async (IJobProviderManager manager, string id, UpdateChainJobBody body, CancellationToken ct) =>
        {
            await manager.UpdateChainJobAsync(body.Provider, id, body.Request, ct);
            return Results.NoContent();
        });

        group.MapPost("/chain-jobs/{id}/trigger", async (IJobProviderManager manager, string id, string provider, CancellationToken ct) =>
        {
            await manager.TriggerChainJobAsync(provider, id, ct);
            return Results.Ok(new { Triggered = true });
        });

        group.MapDelete("/chain-jobs/{id}", async (IJobProviderManager manager, string id, string provider, CancellationToken ct) =>
        {
            await manager.DeleteChainJobAsync(provider, id, ct);
            return Results.NoContent();
        });

        // Host Status & Control
        group.MapGet("/host/status", async (IJobProviderManager manager, string? provider, CancellationToken ct) =>
            Results.Ok(await manager.GetHostStatusAsync(provider, ct)));

        group.MapPost("/host/control", async (IJobProviderManager manager, HostControlBody body, CancellationToken ct) =>
        {
            await manager.ControlHostAsync(body.Provider, body.Action, ct);
            return Results.Ok(new { Success = true, body.Action });
        });

        // Live Cancel & Batch Delete
        group.MapPost("/jobs/{id}/cancel", async (IJobProviderManager manager, string id, string provider, CancellationToken ct) =>
        {
            await manager.CancelJobAsync(provider, id, ct);
            return Results.Ok(new { Cancelled = true });
        });

        group.MapPost("/jobs/batch-delete", async (IJobProviderManager manager, BatchDeleteBody body, CancellationToken ct) =>
        {
            await manager.DeleteJobsBatchAsync(body.Provider, body.Ids, ct);
            return Results.NoContent();
        });

        // Cron Toggle & Occurrences
        group.MapPut("/recurring-jobs/{id}/toggle", async (IJobProviderManager manager, string id, ToggleRecurringJobBody body, CancellationToken ct) =>
        {
            await manager.ToggleRecurringJobAsync(body.Provider, id, body.Enabled, ct);
            return Results.NoContent();
        });

        group.MapGet("/recurring-jobs/{id}/occurrences", async (IJobProviderManager manager, string id, string provider, int page, int pageSize, CancellationToken ct) =>
            Results.Ok(await manager.GetRecurringJobOccurrencesAsync(provider, id, page < 1 ? 1 : page, pageSize < 1 ? 10 : pageSize, ct)));

        group.MapDelete("/recurring-jobs/occurrences/{id}", async (IJobProviderManager manager, string id, string provider, CancellationToken ct) =>
        {
            await manager.DeleteRecurringJobOccurrenceAsync(provider, id, ct);
            return Results.NoContent();
        });

        return app;
    }
}

public record CreateJobBody(string? Provider, JobRequest Request);
public record UpdateJobBody(string Provider, JobRequest Request);
public record CreateRecurringJobBody(string? Provider, RecurringJobRequest Request);
public record UpdateRecurringJobBody(string Provider, RecurringJobRequest Request);
public record CreateChainJobBody(string? Provider, ChainJobRequest Request);
public record UpdateChainJobBody(string Provider, ChainJobRequest Request);
public record HostControlBody(string Provider, string Action);
public record BatchDeleteBody(string Provider, IEnumerable<string> Ids);
public record ToggleRecurringJobBody(string Provider, bool Enabled);
