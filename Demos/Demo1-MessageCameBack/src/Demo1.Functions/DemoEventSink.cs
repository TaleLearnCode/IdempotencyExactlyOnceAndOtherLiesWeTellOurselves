using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Demo1.Shared;
using Microsoft.Extensions.Logging;

namespace Demo1.Functions;

/// <summary>
/// Forwards handler log lines to the Demo 1 web client so its terminal can show them live.
///
/// Strictly best-effort and off the hot path: events are queued and posted in order by a background loop,
/// failures are swallowed, and an unset or unreachable sink never affects message processing. The demo
/// behaves identically when the web client is not running.
/// </summary>
public sealed class DemoEventSink
{
    private readonly Channel<DemoEvent> _queue = Channel.CreateBounded<DemoEvent>(
        new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly Uri? _endpoint;

    public DemoEventSink(ILogger<DemoEventSink> logger)
    {
        var url = Environment.GetEnvironmentVariable("DemoEventSink");
        if (!Uri.TryCreate(url, UriKind.Absolute, out _endpoint))
        {
            logger.LogInformation("DemoEventSink is not configured; events stay in this log only.");
            return;
        }

        _ = Task.Run(PumpAsync);
    }

    public void Emit(DemoEvent e)
    {
        if (_endpoint is not null) _queue.Writer.TryWrite(e);
    }

    private async Task PumpAsync()
    {
        await foreach (var e in _queue.Reader.ReadAllAsync())
        {
            try
            {
                using var response = await _http.PostAsJsonAsync(_endpoint, e, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            catch
            {
                // Web client is not running (or restarting). Ignore: the demo does not depend on it.
            }
        }
    }
}
