using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Lab.Shared;

namespace Lab.Carrier;

/// <summary>
/// Forwards the carrier's log lines to the lab web client so its terminal can show them live.
/// Best effort and off the hot path: events are queued and posted in order by a background loop, and failures are swallowed.
/// The carrier behaves identically when the web client is not running.
/// </summary>
public sealed class CarrierEvents
{
    private readonly Channel<LabEvent> _queue = Channel.CreateBounded<LabEvent>(
        new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly Uri? _endpoint;

    public CarrierEvents(IConfiguration config)
    {
        if (!Uri.TryCreate(config["Lab:EventSink"], UriKind.Absolute, out _endpoint)) return;
        _ = Task.Run(PumpAsync);
    }

    public void Emit(string kind, string level, string text, string? labelId = null)
    {
        // Always echo to the carrier's own console as well.
        Console.WriteLine($"{DateTimeOffset.Now:HH:mm:ss.fff}  {text}");

        if (_endpoint is null) return;
        _queue.Writer.TryWrite(new LabEvent
        {
            Source = "carrier", Kind = kind, Level = level, Text = text, LabelId = labelId, At = DateTimeOffset.Now
        });
    }

    private async Task PumpAsync()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        await foreach (var e in _queue.Reader.ReadAllAsync())
        {
            try
            {
                using var response = await _http.PostAsJsonAsync(_endpoint, e, options);
            }
            catch
            {
                // Web client is not running (or restarting). Ignore: the carrier does not depend on it.
            }
        }
    }
}
