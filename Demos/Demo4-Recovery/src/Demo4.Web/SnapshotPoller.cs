using System.Text.Json;

namespace Demo4.Web;

/// <summary>Publishes a snapshot (order, labels, repair records, audit) to the browser whenever it changes.</summary>
public sealed class SnapshotPoller(Reconciler reconciler, EventHub hub) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? last = null;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(700));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var json = JsonSerializer.Serialize(await reconciler.SnapshotAsync(), EventHub.Json);
                if (json == last) continue;
                last = json;
                hub.PublishState("snapshot", json);
            }
            catch (OperationCanceledException) { break; }
            catch { /* emulator not up yet: try again next tick */ }
        }
    }
}
