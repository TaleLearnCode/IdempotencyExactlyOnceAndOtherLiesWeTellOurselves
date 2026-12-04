using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Demo3.Shared;

namespace Demo3.CarrierApi;

/// <summary>
/// Forwards the carrier's log lines to the Demo 3 web client so its terminal can show them live. Best effort: events are
/// queued and posted in order by a background loop, and failures are swallowed.
/// </summary>
public sealed class CarrierEvents
{
    private readonly Channel<DemoEvent> _queue = Channel.CreateBounded<DemoEvent>(
        new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly Uri? _endpoint;

    public CarrierEvents(IConfiguration config)
    {
        if (!Uri.TryCreate(config["Demo:EventSink"], UriKind.Absolute, out _endpoint)) return;
        _ = Task.Run(PumpAsync);
    }

    public void Emit(string kind, string level, string text, string? operationId = null, string? labelId = null)
    {
        Console.WriteLine($"{DateTimeOffset.Now:HH:mm:ss.fff}  {text}");   // always echo to the carrier's own console

        if (_endpoint is null) return;
        _queue.Writer.TryWrite(new DemoEvent
        {
            Source = "carrier", Kind = kind, Level = level, Text = text, OperationId = operationId, LabelId = labelId, At = DateTimeOffset.Now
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
