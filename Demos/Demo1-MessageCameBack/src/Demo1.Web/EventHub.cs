using System.Text.Json;
using System.Threading.Channels;
using Demo1.Shared;

namespace Demo1.Web;

/// <summary>One server-sent-events frame: <c>event: {Name}</c> / <c>data: {Json}</c>.</summary>
public sealed record Frame(string Name, string Json);

/// <summary>
/// In-memory fan-out for the browser's live feed. Keeps a short backlog of log lines (so a refreshed
/// page repopulates the terminal) and the latest order snapshot.
/// </summary>
public sealed class EventHub
{
    private const int MaxBacklog = 300;

    private readonly object _gate = new();
    private readonly List<Channel<Frame>> _subscribers = new();
    private readonly Queue<Frame> _backlog = new();
    private Frame? _latestOrder;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Log(string source, string level, string kind, string text,
        int? deliveryCount = null, int? reserved = null, string? invocationId = null, string? messageId = null)
        => Publish(new DemoEvent
        {
            Source = source, Level = level, Kind = kind, Text = text,
            DeliveryCount = deliveryCount, Reserved = reserved,
            InvocationId = invocationId, MessageId = messageId, At = DateTimeOffset.Now
        });

    public void Publish(DemoEvent e)
    {
        var frame = new Frame("log", JsonSerializer.Serialize(e, Json));
        lock (_gate)
        {
            _backlog.Enqueue(frame);
            while (_backlog.Count > MaxBacklog) _backlog.Dequeue();
            Broadcast(frame);
        }
    }

    public void PublishOrder(string json)
    {
        var frame = new Frame("order", json);
        lock (_gate)
        {
            _latestOrder = frame;
            Broadcast(frame);
        }
    }

    /// <summary>Tells browsers to clear the visual state, and forgets the old log backlog.</summary>
    public void Reset()
    {
        var frame = new Frame("reset", "{}");
        lock (_gate)
        {
            _backlog.Clear();
            Broadcast(frame);
        }
    }

    public (ChannelReader<Frame> Reader, IReadOnlyList<Frame> Snapshot, Action Unsubscribe) Subscribe()
    {
        var channel = Channel.CreateUnbounded<Frame>(new UnboundedChannelOptions { SingleReader = true });
        lock (_gate)
        {
            var snapshot = new List<Frame>(_backlog);
            if (_latestOrder is not null) snapshot.Add(_latestOrder);
            _subscribers.Add(channel);
            return (channel.Reader, snapshot, () =>
            {
                lock (_gate) _subscribers.Remove(channel);
                channel.Writer.TryComplete();
            });
        }
    }

    private void Broadcast(Frame frame)
    {
        foreach (var s in _subscribers) s.Writer.TryWrite(frame);
    }
}
