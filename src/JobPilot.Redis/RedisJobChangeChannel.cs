using System.Globalization;
using JobPilot.Providers;
using StackExchange.Redis;

namespace JobPilot.Redis;

/// <summary>Redis publish/subscribe. Messages are <c>sender|kinds|provider</c>.</summary>
internal sealed class RedisJobChangeChannel : IJobChangeChannel, IAsyncDisposable
{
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

    public async Task SendAsync(JobChange change, CancellationToken cancellationToken)
    {
        var connection = await ConnectAsync(cancellationToken);
        var message = string.Create(CultureInfo.InvariantCulture, $"{_sender}|{(int)change.Kinds}|{change.Provider}");
        await connection.GetSubscriber().PublishAsync(_channel, message).WaitAsync(cancellationToken);
    }

    public async Task ListenAsync(Action<JobChange> received, CancellationToken cancellationToken)
    {
        // The client subscribes again by itself after a lost connection.
        var messages = await (await ConnectAsync(cancellationToken)).GetSubscriber().SubscribeAsync(_channel).WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                var message = await messages.ReadAsync(cancellationToken);
                if (Parse(message.Message) is { } change)
                {
                    received(change);
                }
            }
        }
        finally
        {
            await messages.UnsubscribeAsync(CommandFlags.FireAndForget);
        }
    }

    private JobChange? Parse(string? message)
    {
        var parts = message?.Split('|', 3);
        return parts is { Length: 3 } && parts[0] != _sender && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var kinds)
            ? new JobChange(parts[2], (JobChangeKinds)kinds)
            : null;
    }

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
