using System.Net.Http.Json;
using System.Text.Json;
using Lab.Shared;

namespace Lab.Web;

/// <summary>
/// Asks the carrier for its labels a couple of times a second and pushes the list to the browser whenever it changes.
/// This is the ground truth panel for the outside world: what the carrier actually holds, independent of what the
/// Function believes happened.
/// </summary>
public sealed class LabelsPoller(EventHub hub, HttpClient carrier) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? last = null;

        while (!stoppingToken.IsCancellationRequested)
        {
            Label[]? labels = null;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                labels = await carrier.GetFromJsonAsync<Label[]>($"/labels?orderId={LabDefaults.OrderId}", timeout.Token);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Carrier not reachable yet; the status pill shows it.
            }

            var json = JsonSerializer.Serialize(new { reachable = labels is not null, labels = labels ?? Array.Empty<Label>() }, EventHub.Json);
            if (json != last)
            {
                last = json;
                hub.PublishState("labels", json);
            }

            try { await Task.Delay(400, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
