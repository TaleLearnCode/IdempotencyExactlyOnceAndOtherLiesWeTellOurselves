using System.Diagnostics;
using System.Net.Http.Json;
using Demo2.Shared;

namespace Demo2.Web;

/// <summary>One attempt by Northstar to get a label from the carrier.</summary>
public sealed class Attempt
{
    public int Number { get; init; }
    public string RequestId { get; init; } = string.Empty;
    public DateTimeOffset StartedAt { get; init; }

    /// <summary>pending | created | timeout | error</summary>
    public string Outcome { get; set; } = "pending";
    public string? LabelId { get; set; }
    public int Ms { get; set; }
}

/// <summary>
/// THE NAIVE CLIENT. Northstar's shipping code: call the carrier with a timeout; if the call fails, try again.
///
/// It treats "I did not get an answer" as "it failed". There is no operation identity in the request, so the carrier
/// cannot tell a retry from a brand-new shipment. (The X-Request-Id header changes on every attempt on purpose.)
/// </summary>
public sealed class NorthstarShipping
{
    private readonly HttpClient _http;
    private readonly EventHub _hub;
    private readonly int _timeoutMs;
    private readonly int _backoffMs;
    private readonly object _gate = new();
    private readonly List<Attempt> _attempts = new();

    public NorthstarShipping(IConfiguration config, EventHub hub)
    {
        _hub = hub;
        _timeoutMs = config.GetValue("Northstar:TimeoutMs", 5000);
        _backoffMs = config.GetValue("Northstar:RetryBackoffMs", 1000);
        _http = new HttpClient
        {
            BaseAddress = new Uri(config["Carrier:BaseUrl"] ?? "http://localhost:7202"),
            Timeout = Timeout.InfiniteTimeSpan   // the per-attempt timeout below is the only one
        };
    }

    public int TimeoutMs => _timeoutMs;

    public bool CanRetry
    {
        get { lock (_gate) return _attempts.Count > 0 && _attempts[^1].Outcome == "timeout"; }
    }

    public async Task ResetAsync()
    {
        _hub.Reset();
        _hub.Log("operator", "info", "cmd", "$ reset");
        lock (_gate) _attempts.Clear();
        PublishState();

        try
        {
            using var response = await _http.PostAsync("/admin/reset", null);
            response.EnsureSuccessStatusCode();
            _hub.Log("operator", "ok", "reset-done", $"Order {DemoDefaults.OrderId} reset: no labels at the carrier, no attempts.");
        }
        catch (Exception ex)
        {
            _hub.Log("system", "error", "error", $"reset failed: could not reach the carrier ({ex.Message}). Is Demo2.CarrierApi running on {_http.BaseAddress}?");
            throw;
        }
    }

    /// <summary>First request. With <paramref name="injectFault"/> the carrier commits, then stalls past our timeout.</summary>
    public Task<Attempt> SendAsync(bool injectFault)
    {
        _hub.Log("operator", "info", "cmd", injectFault ? "$ ship --fault CommitThenDelay" : "$ ship");
        return AttemptAsync(injectFault);
    }

    /// <summary>The naive retry: "that failed, try again". New request, new request id, no identity.</summary>
    public async Task<Attempt?> RetryAsync()
    {
        if (!CanRetry) return null;

        _hub.Log("operator", "info", "cmd", "$ retry");
        _hub.Log("northstar", "warn", "retry-wait",
            $"RETRY     the request failed, so try again (backoff {_backoffMs} ms)");
        await Task.Delay(_backoffMs);
        return await AttemptAsync(injectFault: false);
    }

    private async Task<Attempt> AttemptAsync(bool injectFault)
    {
        var requestId = Guid.NewGuid().ToString("N")[..8];
        Attempt attempt;
        lock (_gate)
        {
            attempt = new Attempt { Number = _attempts.Count + 1, RequestId = requestId, StartedAt = DateTimeOffset.Now };
            _attempts.Add(attempt);
        }
        PublishState();

        _hub.Log("northstar", "info", "request",
            $"REQUEST   #{attempt.Number} POST /labels order={DemoDefaults.OrderId} request={requestId} (will wait {_timeoutMs} ms)",
            attempt.Number, ms: _timeoutMs);

        var stopwatch = Stopwatch.StartNew();
        using var cts = new CancellationTokenSource(_timeoutMs);
        using var message = new HttpRequestMessage(HttpMethod.Post, "/labels")
        {
            Content = JsonContent.Create(new CreateLabelRequest(DemoDefaults.OrderId))
        };
        message.Headers.Add(DemoDefaults.RequestIdHeader, requestId);
        if (injectFault) message.Headers.Add(DemoDefaults.FaultHeader, DemoDefaults.CommitThenDelay);

        try
        {
            using var response = await _http.SendAsync(message, cts.Token);
            response.EnsureSuccessStatusCode();
            var label = await response.Content.ReadFromJsonAsync<Label>(cts.Token);

            attempt.Outcome = "created";
            attempt.LabelId = label?.LabelId;
            attempt.Ms = (int)stopwatch.ElapsedMilliseconds;
            _hub.Log("northstar", "ok", "response",
                $"RESPONSE  #{attempt.Number} 201 Created label={attempt.LabelId} ({attempt.Ms} ms)",
                attempt.Number, attempt.LabelId, attempt.Ms);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            attempt.Outcome = "timeout";
            attempt.Ms = (int)stopwatch.ElapsedMilliseconds;
            _hub.Log("northstar", "error", "timeout",
                $"TIMEOUT   #{attempt.Number} no response after {_timeoutMs} ms. Did it work? We cannot tell.",
                attempt.Number, ms: attempt.Ms);
        }
        catch (Exception ex)
        {
            attempt.Outcome = "error";
            attempt.Ms = (int)stopwatch.ElapsedMilliseconds;
            _hub.Log("northstar", "error", "error", $"ERROR     #{attempt.Number} {ex.Message}", attempt.Number, ms: attempt.Ms);
        }

        PublishState();
        return attempt;
    }

    private void PublishState()
    {
        List<Attempt> copy;
        lock (_gate) copy = _attempts.Select(a => new Attempt
        {
            Number = a.Number, RequestId = a.RequestId, StartedAt = a.StartedAt, Outcome = a.Outcome, LabelId = a.LabelId, Ms = a.Ms
        }).ToList();

        _hub.PublishState("state", new { timeoutMs = _timeoutMs, canRetry = copy.Count > 0 && copy[^1].Outcome == "timeout", attempts = copy });
    }
}
