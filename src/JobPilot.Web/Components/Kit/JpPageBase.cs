using JobPilot.Jobs;
using JobPilot.Live;
using JobPilot.Web.Services;
using Microsoft.AspNetCore.Components;

namespace JobPilot.Web.Components.Kit;

/// <summary>
/// Base for dashboard pages: reports failures as toasts, and refreshes the page (at most every 2 s)
/// when the scheduler's data changes, if the user has live updates on.
/// </summary>
public abstract class JpPageBase : ComponentBase, IDisposable
{
    private IDisposable? _subscription;
    private DateTimeOffset _lastRefresh = DateTimeOffset.MinValue;
    private bool _refreshQueued;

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
        await RunAsync(LoadAsync);
        Loading = false;
        if (Clock.Preferences.LiveUpdates)
        {
            _subscription = Monitor.Subscribe(_ => OnDataChanged());
        }
    }

    /// <summary>Loads everything the page shows. Called on start and on live updates.</summary>
    protected abstract Task LoadAsync();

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

    protected Task ReloadAsync() => RunAsync(LoadAsync);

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

    private void OnDataChanged()
    {
        if (_refreshQueued)
        {
            return;
        }

        _refreshQueued = true;
        _ = InvokeAsync(async () =>
        {
            var wait = TimeSpan.FromSeconds(2) - (DateTimeOffset.UtcNow - _lastRefresh);
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait);
            }

            _refreshQueued = false;
            _lastRefresh = DateTimeOffset.UtcNow;
            try
            {
                await LoadAsync();
                StateHasChanged();
            }
            catch (JobPilotException)
            {
                // A background refresh failing is not worth a toast; the next one will retry.
            }
            catch (ObjectDisposedException)
            {
            }
        });
    }

    public virtual void Dispose()
    {
        _subscription?.Dispose();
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
