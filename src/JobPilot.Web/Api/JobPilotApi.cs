using System.Text.Json;
using System.Text.Json.Serialization;
using JobPilot.Jobs;
using JobPilot.Web.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot.Web.Api;

/// <summary>REST API under <c>{RoutePath}/api/v1</c>. Every endpoint needs a JobPilot session cookie or an API key.</summary>
internal static class JobPilotApi
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static void MapJobPilotApi(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/v1")
            .RequireAuthorization(JobPilotAuth.Policy)
            .AddEndpointFilter(HandleErrorsAsync)
            .WithTags("JobPilot")
            .DisableAntiforgery();

        // Meta
        api.MapGet("/providers", (JobService s) => Ok(s.Providers.Select(p => new { p.Key, p.DisplayName, p.Version, p.Capabilities, ScheduleTimeZone = p.ScheduleTimeZone.Id })));
        api.MapGet("/functions", async (JobService s, string? provider, CancellationToken ct) => Ok(await s.GetFunctionsAsync(provider, cancellationToken: ct)));
        api.MapGet("/me", async (JobService s, CancellationToken ct) =>
        {
            var a = await s.GetAccessAsync(ct);
            return Ok(new { a.Kind, a.DisplayName, Role = a.Role.Name, a.CanManageAccess, a.CanControlHost, AllGroups = a.SeesAllGroups, a.GroupIds });
        });

        // Statistics
        api.MapGet("/stats/summary", async (JobService s, int? hours, string? provider, CancellationToken ct) =>
            Ok(await s.GetSummaryAsync(TimeRange.LastHours(Math.Clamp(hours ?? 24, 1, 24 * 90)), provider, ct)));
        api.MapGet("/stats/timeline", async (JobService s, int? days, string? timeZone, string? provider, CancellationToken ct) =>
        {
            var zone = Access.PreferenceService.TryFindTimeZone(timeZone, out var z) ? z : TimeZoneInfo.Utc;
            return Ok(await s.GetDailyTimelineAsync(days ?? 14, zone, provider, ct));
        });
        api.MapGet("/stats/upcoming", async (JobService s, int? count, string? provider, CancellationToken ct) => Ok(await s.GetUpcomingAsync(count ?? 10, provider, ct)));
        api.MapGet("/stats/running", async (JobService s, string? provider, CancellationToken ct) => Ok(await s.GetRunningAsync(provider, ct)));
        api.MapGet("/stats/failures", async (JobService s, int? count, string? provider, CancellationToken ct) => Ok(await s.GetRecentFailuresAsync(count ?? 10, provider, ct)));

        // One-time jobs
        api.MapGet("/jobs", async (JobService s, JobStatus? status, string? search, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize,
                string? provider, CancellationToken ct) =>
            Ok(await s.QueryJobsAsync(new JobQuery { Status = status, Search = search, From = from, To = to, Page = page ?? 1, PageSize = pageSize ?? 25 }, provider, ct)));
        api.MapGet("/jobs/{id}", async (JobService s, string id, string? provider, CancellationToken ct) => Ok(await s.GetJobAsync(id, provider, ct)));
        api.MapPost("/jobs", async (HttpContext http, JobService s, string? provider, CancellationToken ct) =>
        {
            var id = await s.CreateJobAsync(await BodyAsync<OneTimeJobRequest>(http), provider, ct);
            return Results.Json(new { id }, Json, statusCode: StatusCodes.Status201Created);
        });
        api.MapPut("/jobs/{id}", async (HttpContext http, JobService s, string id, string? provider, CancellationToken ct) =>
        {
            await s.UpdateJobAsync(id, await BodyAsync<OneTimeJobRequest>(http), provider, ct);
            return Results.NoContent();
        });
        api.MapDelete("/jobs/{id}", async (JobService s, string id, string? provider, CancellationToken ct) =>
        {
            await s.DeleteJobsAsync(new[] { id }, provider, ct);
            return Results.NoContent();
        });
        api.MapPost("/jobs/delete", async (HttpContext http, JobService s, string? provider, CancellationToken ct) =>
            Ok(new { deleted = await s.DeleteJobsAsync((await BodyAsync<IdsBody>(http)).Ids, provider, ct) }));
        api.MapPost("/jobs/{id}/cancel", async (JobService s, string id, string? provider, CancellationToken ct) =>
            Ok(new { cancelled = await s.CancelJobAsync(id, provider, ct) }));
        api.MapPost("/jobs/{id}/retry", async (JobService s, string id, string? provider, CancellationToken ct) =>
            Ok(new { id = await s.RetryJobAsync(id, provider, ct) }));

        // Recurring jobs
        api.MapGet("/recurring", async (JobService s, string? search, bool? enabled, int? page, int? pageSize, string? provider, CancellationToken ct) =>
            Ok(await s.QueryRecurringAsync(new RecurringJobQuery { Search = search, IsEnabled = enabled, Page = page ?? 1, PageSize = pageSize ?? 25 }, provider, ct)));
        api.MapGet("/recurring/{id}", async (JobService s, string id, string? provider, CancellationToken ct) => Ok(await s.GetRecurringAsync(id, provider, ct)));
        api.MapPost("/recurring", async (HttpContext http, JobService s, string? provider, CancellationToken ct) =>
        {
            var id = await s.CreateRecurringAsync(await BodyAsync<RecurringJobRequest>(http), provider, ct);
            return Results.Json(new { id }, Json, statusCode: StatusCodes.Status201Created);
        });
        api.MapPut("/recurring/{id}", async (HttpContext http, JobService s, string id, string? provider, CancellationToken ct) =>
        {
            await s.UpdateRecurringAsync(id, await BodyAsync<RecurringJobRequest>(http), provider, ct);
            return Results.NoContent();
        });
        api.MapPost("/recurring/{id}/pause", async (JobService s, string id, string? provider, CancellationToken ct) =>
        {
            await s.SetRecurringEnabledAsync(id, false, provider, ct);
            return Results.NoContent();
        });
        api.MapPost("/recurring/{id}/resume", async (JobService s, string id, string? provider, CancellationToken ct) =>
        {
            await s.SetRecurringEnabledAsync(id, true, provider, ct);
            return Results.NoContent();
        });
        api.MapPost("/recurring/{id}/trigger", async (JobService s, string id, string? provider, CancellationToken ct) =>
        {
            await s.TriggerRecurringAsync(id, provider, ct);
            return Results.Accepted();
        });
        api.MapDelete("/recurring/{id}", async (JobService s, string id, string? provider, CancellationToken ct) =>
        {
            await s.DeleteRecurringAsync(id, provider, ct);
            return Results.NoContent();
        });
        api.MapGet("/recurring/{id}/runs", async (JobService s, string id, JobStatus? status, int? page, int? pageSize, string? provider, CancellationToken ct) =>
            Ok(await s.QueryRecurringRunsAsync(id, new RunQuery { Status = status, Page = page ?? 1, PageSize = pageSize ?? 25 }, provider, ct)));
        api.MapDelete("/recurring/runs/{runId}", async (JobService s, string runId, string? provider, CancellationToken ct) =>
        {
            await s.DeleteRecurringRunAsync(runId, provider, ct);
            return Results.NoContent();
        });

        // Chains
        api.MapGet("/chains", async (JobService s, string? search, int? page, int? pageSize, string? provider, CancellationToken ct) =>
            Ok(await s.QueryChainsAsync(new ChainQuery { Search = search, Page = page ?? 1, PageSize = pageSize ?? 25 }, provider, ct)));
        api.MapGet("/chains/{id}", async (JobService s, string id, string? provider, CancellationToken ct) => Ok(await s.GetChainAsync(id, provider, ct)));
        api.MapPost("/chains", async (HttpContext http, JobService s, string? provider, CancellationToken ct) =>
        {
            var id = await s.CreateChainAsync(await BodyAsync<ChainRequest>(http), provider, ct);
            return Results.Json(new { id }, Json, statusCode: StatusCodes.Status201Created);
        });
        api.MapPut("/chains/{id}", async (HttpContext http, JobService s, string id, string? provider, CancellationToken ct) =>
        {
            await s.UpdateChainAsync(id, await BodyAsync<ChainRequest>(http), provider, ct);
            return Results.NoContent();
        });
        api.MapPost("/chains/{id}/trigger", async (JobService s, string id, string? provider, CancellationToken ct) =>
            Ok(new { id = await s.TriggerChainAsync(id, provider, ct) }));
        api.MapDelete("/chains/{id}", async (JobService s, string id, string? provider, CancellationToken ct) =>
        {
            await s.DeleteChainAsync(id, provider, ct);
            return Results.NoContent();
        });

        // Host
        api.MapGet("/host", async (JobService s, string? provider, CancellationToken ct) => Ok(await s.GetHostStatusAsync(provider, ct)));
        api.MapPost("/host/{action}", async (JobService s, HostAction action, string? provider, CancellationToken ct) =>
        {
            await s.ControlHostAsync(action, provider, ct);
            return Results.NoContent();
        });
    }

    private sealed record IdsBody(IReadOnlyCollection<string> Ids);

    private static IResult Ok(object? value) => Results.Json(value, Json);

    private static async Task<T> BodyAsync<T>(HttpContext http)
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(Json, http.RequestAborted)
                   ?? throw new JobPilotValidationException("The request body is empty.");
        }
        catch (JsonException ex)
        {
            throw new JobPilotValidationException("The request body isn't valid JSON for this endpoint: " + ex.Message, ex);
        }
    }

    private static async ValueTask<object?> HandleErrorsAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (NotFoundException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound, title: "Not found");
        }
        catch (ForbiddenException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status403Forbidden, title: "Forbidden");
        }
        catch (JobPilotValidationException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "Invalid request");
        }
        catch (NotSupportedByProviderException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status501NotImplemented, title: "Not supported");
        }
        catch (JobPilotException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict, title: "Could not complete the request");
        }
    }
}
