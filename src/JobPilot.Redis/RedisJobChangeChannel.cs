using System.Text.Json;
using System.Text.Json.Serialization;
using JobPilot.Jobs;
using JobPilot.Providers;
using StackExchange.Redis;

namespace JobPilot.Redis;

/// <summary>
/// Redis publish/subscribe. Messages are JSON: who sent it, and the changes with how old they are, so that servers don't need
/// the same clock. Error texts stay on the server, because they can quote a job's data.
/// </summary>
internal sealed class RedisJobChangeChannel : IJobChangeChannel, IAsyncDisposable
{
    private const string ErrorElsewhere = "It failed on another server. Reload the page to see the error.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ConfigurationOptions _configuration;
    private readonly RedisChannel _channel;
    private readonly string _sender = Guid.NewGuid().ToString("N");
    private readonly SemaphoreSlim _connecting = new(1);
    private ConnectionMultiplexer? _connection;

    public RedisJobChangeChannel(string configuration, string channelName)
    {
        _configuration = ConfigurationOptions.Parse(configuration);
        // Keep reconnecting instead of failing for good when Redis is down at startup, and fail fast instead of queueing messages.
        _configuration.AbortOnConnectFail = false;
        _configuration.BacklogPolicy = BacklogPolicy.FailFast;
        _channel = RedisChannel.Literal(channelName);
    }

    public async Task SendAsync(IReadOnlyList<JobChange> changes, CancellationToken cancellationToken)
    {
        var connection = await ConnectAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var message = JsonSerializer.Serialize(new Message(_sender,
            changes.Select(c => new Item((now - c.At).TotalMilliseconds, WithoutErrors(c))).ToList()), Json);
        await connection.GetSubscriber().PublishAsync(_channel, message).WaitAsync(cancellationToken);
    }

    public async Task ListenAsync(Action<IReadOnlyList<JobChange>> received, CancellationToken cancellationToken)
    {
        // The client subscribes again by itself after a lost connection.
        var messages = await (await ConnectAsync(cancellationToken)).GetSubscriber().SubscribeAsync(_channel).WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                var message = await messages.ReadAsync(cancellationToken);
                if (Parse(message.Message) is { } changes)
                {
                    received(changes);
                }
            }
        }
        finally
        {
            await messages.UnsubscribeAsync(CommandFlags.FireAndForget);
        }
    }

    private IReadOnlyList<JobChange>? Parse(string? text)
    {
        Message? message;
        try
        {
            message = string.IsNullOrEmpty(text) ? null : JsonSerializer.Deserialize<Message>(text, Json);
        }
        catch (JsonException)
        {
            return null; // from another version of JobPilot, or not from JobPilot at all
        }

        if (message is not { Changes: { } items } || message.Sender == _sender)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        return items.Where(i => i?.Change is not null).Select(i => WithNote(i.Change) with { At = now.AddMilliseconds(-Math.Clamp(i.Age, 0, 60_000)) }).ToList();
    }

    private static JobChange WithoutErrors(JobChange change) => change with
    {
        Job = change.Job is { } job ? job with { Error = null } : null,
        Chain = change.Chain is { } chain
            ? chain with { Steps = chain.Steps.Select(s => s with { Error = null, ArgumentsJson = null }).ToList() }
            : null,
        Host = change.Host is { } host ? host with { LastError = null } : null
    };

    private static JobChange WithNote(JobChange change) =>
        change.Job is { Status: JobStatus.Failed } job ? change with { Job = job with { Error = ErrorElsewhere } } : change;

    private sealed record Item(double Age, JobChange Change);

    private sealed record Message(string Sender, List<Item> Changes);

    private async Task<ConnectionMultiplexer> ConnectAsync(CancellationToken cancellationToken)
    {
        if (_connection is { } connected)
        {
            return connected;
        }

        await _connecting.WaitAsync(cancellationToken);
        try
        {
            return _connection ??= await ConnectionMultiplexer.ConnectAsync(_configuration);
        }
        finally
        {
            _connecting.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is { } connection)
        {
            await connection.DisposeAsync();
        }
    }
}
