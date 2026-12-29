using JobPilot.Jobs;
using JobPilot.Live;
using JobPilot.Providers;
using JobPilot.Web.Live;
using JobPilot.Web.Services;
using Microsoft.AspNetCore.Components;

namespace JobPilot.Web.Components.Kit;

/// <summary>
/// Base for dashboard pages: reports failures as toasts, and hands live pages the jobs that changed. Pages read the database
/// when they open and when the user does something, never to follow what jobs do.
/// </summary>
public abstract class JpPageBase : ComponentBase, IDisposable
{
    private static readonly TimeSpan RunningTimesEvery = TimeSpan.FromSeconds(2);
    private readonly CancellationTokenSource _closed = new();
    private LiveFeed? _live;

    [Inject] protected JobService Jobs { get; set; } = default!;
    [Inject] protected ToastService Toasts { get; set; } = default!;
    [Inject] protected UserClock Clock { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] private JobChangeMonitor Monitor { get; set; } = default!;

    [CascadingParameter] protected ShellState Shell { get; set; } = default!;

    protected bool Loading { get; private set; } = true;

    protected sealed override async Task OnInitializedAsync()
    {
        await Clock.EnsureLoadedAsync();
        if (UpdatesLive && Clock.Preferences.LiveUpdates)
        {
            // Listening starts before loading, so nothing falls between the two.
            _live = new LiveFeed(Monitor, Shell.Provider.Key, InvokeAsync, ShowChangesAsync);
        }

        await RunAsync(LoadNowAsync);
        Loading = false;
        if (_live is not null)
        {
            _ = KeepRunningTimesMovingAsync();
        }
    }

    /// <summary>Whether the page shows how long a job has been running, which changes without anything being reported.</summary>
    protected virtual bool ShowsRunningTime => false;

    /// <summary>Whether <see cref="Apply"/> keeps this page current.</summary>
    protected virtual bool UpdatesLive => false;

    /// <summary>
    /// Shows changes, oldest first, by updating what the page already holds. It must not load anything. They are only about
    /// functions the user may see.
    /// </summary>
    protected virtual void Apply(IReadOnlyList<JobChange> changes)
    {
    }

    /// <summary>Loads everything the page shows. Call <see cref="LoadNowAsync"/> to run it again.</summary>
    protected abstract Task LoadAsync();

    /// <summary>Loads the page again. Use it after an action.</summary>
    protected Task LoadNowAsync() => _live is null
        ? LoadAsync()
        : _live.LoadAsync(async () =>
        {
            var visible = await Jobs.GetVisibleFunctionsAsync();
            await LoadAsync();
            return visible;
        });

    /// <summary>Runs an action; turns JobPilot errors into toasts. Returns false if it failed.</summary>
    protected async Task<bool> RunAsync(Func<Task> action, string? success = null)
    {
        try
        {
            await action();
            if (success is not null)
            {
                Toasts.Success(success);
            }

            return true;
        }
        catch (JobPilotException ex)
        {
            Toasts.Error(ex.Message);
            return false;
        }
    }

    protected Task ReloadAsync() => RunAsync(LoadNowAsync);

    /// <summary>Reads a query-string value from the current URL.</summary>
    protected string? Query(string name)
    {
        var query = new Uri(Nav.Uri).Query;
        return string.IsNullOrEmpty(query) ? null : System.Web.HttpUtility.ParseQueryString(query)[name];
    }

    /// <summary>Updates query-string values without adding a history entry, so filters and open panels can be shared as links.</summary>
    protected void SetQuery(params (string Name, object? Value)[] values)
    {
        var parameters = values.ToDictionary(v => v.Name, v => v.Value is string s && s.Length == 0 ? null : v.Value);
        Nav.NavigateTo(Nav.GetUriWithQueryParameters(parameters), replace: true);
    }

    private async Task ShowChangesAsync(IReadOnlyList<JobChange> changes)
    {
        if (changes.Any(c => c.AccessOf == "*"))
        {
            // An admin changed a role or a group. What this user may see is looked up again, once.
            try
            {
                await LoadNowAsync();
            }
            catch (JobPilotException)
            {
                Nav.NavigateTo(Nav.Uri, forceLoad: true);
                return;
            }
        }
        else if (changes.Where(c => c.AccessOf is null).ToList() is { Count: > 0 } jobs)
        {
            Apply(jobs);
        }

        StateHasChanged();
    }

    /// <summary>Draws the page again while it shows a running job. It loads nothing.</summary>
    private async Task KeepRunningTimesMovingAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(RunningTimesEvery);
            while (await timer.WaitForNextTickAsync(_closed.Token))
            {
                await InvokeAsync(() =>
                {
                    if (ShowsRunningTime)
                    {
                        Apply(Array.Empty<JobChange>());
                        StateHasChanged();
                    }
                });
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // the page closed
        }
    }

    public virtual void Dispose()
    {
        _closed.Cancel();
        _closed.Dispose();
        _live?.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>Shared by the layout with every page: who is signed in and what the provider supports.</summary>
public sealed class ShellState
{
    public ShellState(CallerContext context)
    {
        Context = context;
    }

    public CallerContext Context { get; }

    public Access.JobPilotAccess Access => Context.Access;

    public Providers.ProviderDescriptor Provider => Context.Provider;

    public bool Supports(Providers.ProviderCapabilities capability) => Context.Supports(capability);

    public IReadOnlyList<FunctionInfo> Functions => Context.VisibleFunctions;
}
