using System.Text.Json;
using System.Threading.Channels;
using Demo4.Shared;

namespace Demo4.Web;

/// <summary>One server-sent-events frame: <c>event: {Name}</c> / <c>data: {Json}</c>.</summary>
public sealed record Frame(string Name, string Json);

/// <summary>
/// In-memory fan-out for the browser's live feed. Keeps a short backlog of log lines (so a refreshed page repopulates the
/// terminal) and the latest snapshot of each state frame.
/// </summary>
public sealed class EventHub
{
    private const int MaxBacklog = 300;

    private readonly object _gate = new();
    private readonly List<Channel<Frame>> _subscribers = new();
    private readonly Queue<Frame> _backlog = new();
    private readonly Dictionary<string, Frame> _latest = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Log(string source, string level, string kind, string text,
        string? repairId = null, string? labelId = null, int? versionBefore = null, int? versionAfter = null)
        => Publish(new DemoEvent
        {
            Source = source, Level = level, Kind = kind, Text = text,
            RepairId = repairId, LabelId = labelId, VersionBefore = versionBefore, VersionAfter = versionAfter,
            At = DateTimeOffset.Now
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

    public void PublishState(string name, string json)
    {
        var frame = new Frame(name, json);
        lock (_gate)
        {
            _latest[name] = frame;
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
            foreach (var name in _latest.Keys.Where(k => k != "snapshot").ToList()) _latest.Remove(name);
            Broadcast(frame);
        }
    }

    public (ChannelReader<Frame> Reader, IReadOnlyList<Frame> Snapshot, Action Unsubscribe) Subscribe()
    {
        var channel = Channel.CreateUnbounded<Frame>(new UnboundedChannelOptions { SingleReader = true });
        lock (_gate)
        {
            var snapshot = new List<Frame>(_backlog);
            snapshot.AddRange(_latest.Values);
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
