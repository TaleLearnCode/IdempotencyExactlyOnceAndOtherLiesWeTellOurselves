using System.Net.Http.Json;
using Demo2.Shared;

namespace Demo2.Web;

/// <summary>
/// Asks the carrier for its labels a couple of times a second and pushes the list to the browser whenever it changes.
/// This is the ground truth panel: what the carrier actually holds, independent of what Northstar believes happened.
/// </summary>
public sealed class LabelsPoller(EventHub hub, IConfiguration config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var http = new HttpClient
        {
            BaseAddress = new Uri(config["Carrier:BaseUrl"] ?? "http://localhost:7202"),
            Timeout = TimeSpan.FromSeconds(2)
        };
        string? last = null;

        while (!stoppingToken.IsCancellationRequested)
        {
            Label[]? labels = null;
            try
            {
                labels = await http.GetFromJsonAsync<Label[]>($"/labels?orderId={DemoDefaults.OrderId}", stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Carrier not reachable yet; the status pill shows it.
            }

            var snapshot = new { reachable = labels is not null, labels = labels ?? Array.Empty<Label>() };
            var key = System.Text.Json.JsonSerializer.Serialize(snapshot, EventHub.Json);
            if (key != last)
            {
                last = key;
                hub.PublishState("labels", snapshot);
            }

            try { await Task.Delay(400, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
