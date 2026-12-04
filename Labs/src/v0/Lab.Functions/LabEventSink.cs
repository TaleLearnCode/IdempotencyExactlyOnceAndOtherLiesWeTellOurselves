using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Lab.Shared;
using Microsoft.Extensions.Logging;

namespace Lab.Functions;

/// <summary>
/// Forwards handler log lines to the lab web client so its terminal can show them live.
///
/// Strictly best-effort and off the hot path: events are queued and posted in order by a background loop,
/// failures are swallowed, and an unset or unreachable sink never affects message processing. The app
/// behaves identically when the web client is not running.
/// </summary>
public sealed class LabEventSink
{
    private readonly Channel<LabEvent> _queue = Channel.CreateBounded<LabEvent>(
        new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly Uri? _endpoint;

    public LabEventSink(ILogger<LabEventSink> logger)
    {
        var url = Environment.GetEnvironmentVariable("LabEventSink");
        if (!Uri.TryCreate(url, UriKind.Absolute, out _endpoint))
        {
            logger.LogInformation("LabEventSink is not configured; events stay in this log only.");
            return;
        }

        _ = Task.Run(PumpAsync);
    }

    public void Emit(LabEvent e)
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
                // Web client is not running (or restarting). Ignore: the app does not depend on it.
            }
        }
    }
}
