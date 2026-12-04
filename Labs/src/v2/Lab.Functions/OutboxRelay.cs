using System.Net.Http.Json;
using Lab.Shared;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lab.Functions;

/// <summary>
/// LAB 3: CONTAIN THE OUTSIDE WORLD. The outbox relay finds outbox records that are still Pending and asks the carrier for
/// the label. It may call the carrier more than once for the same record: after a timeout it cannot tell whether the
/// carrier did the work, so it simply tries again. That is only safe because every call carries the same
/// Idempotency-Key, derived from the operation, so the carrier recognises a repeat and returns the original label.
///
/// Deliberately small: a polling loop in the Function host. A production relay might use the Cosmos DB change feed.
/// </summary>
public sealed class OutboxRelay(CosmosClient cosmos, LabEventSink sink, ILogger<OutboxRelay> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var timeoutMs = int.TryParse(Environment.GetEnvironmentVariable("CarrierTimeoutMs"), out var t) ? t : 5000;
        using var http = new HttpClient
        {
            BaseAddress = new Uri(Environment.GetEnvironmentVariable("CarrierBaseUrl") ?? "http://localhost:7402"),
            Timeout = Timeout.InfiniteTimeSpan   // the per-call timeout is applied below
        };
        var container = cosmos.GetContainer(
            Environment.GetEnvironmentVariable("CosmosDatabase") ?? "lab",
            Environment.GetEnvironmentVariable("CosmosContainer") ?? "order-workflow");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PublishPendingAsync(container, http, timeoutMs, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Cosmos not ready (database not created yet) or carrier down. Quietly try again.
                logger.LogDebug(ex, "Outbox relay pass failed; will retry.");
            }

            try { await Task.Delay(500, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task PublishPendingAsync(Container container, HttpClient http, int timeoutMs, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition("SELECT * FROM c WHERE c.type = 'outbox' AND c.status = 'Pending'");
        var pending = new List<OutboxRecord>();
        using (var iterator = container.GetItemQueryIterator<OutboxRecord>(query))
        {
            while (iterator.HasMoreResults) pending.AddRange(await iterator.ReadNextAsync(cancellationToken));
        }

        foreach (var record in pending)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/labels")
            {
                Content = JsonContent.Create(new CreateLabelRequest(record.OrderId))
            };
            request.Headers.Add(LabDefaults.RequestIdHeader, Guid.NewGuid().ToString("N")[..8]);

            // LAB: begin 3.2 Send an Idempotency-Key derived from the operation, the same on every attempt.
            var key = record.OperationId;
            request.Headers.Add(LabDefaults.IdempotencyKeyHeader, key);
            // LAB: start
            //> string? key = null;
            // LAB: end

            record.Attempts += 1;
            Log("relay-publish", "info",
                $"RELAY     outbox {record.OperationId} attempt {record.Attempts}: POST /labels Idempotency-Key={key ?? "(none)"} " +
                $"(will wait {timeoutMs} ms)", record);

            Label? label = null;
            var replayed = false;
            string? failure = null;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(timeoutMs);
                using var response = await http.SendAsync(request, timeout.Token);
                response.EnsureSuccessStatusCode();
                label = await response.Content.ReadFromJsonAsync<Label>(timeout.Token);
                replayed = response.Headers.Contains(LabDefaults.ReplayedHeader);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                failure = $"no response after {timeoutMs} ms (did it work? we cannot tell)";
            }
            catch (HttpRequestException ex)
            {
                failure = ex.Message;
            }

            if (label is null)
            {
                // Record the attempt; the record stays Pending and the next pass tries again.
                await container.ReplaceItemAsync(record, record.Id, new PartitionKey(record.OrderId),
                    new ItemRequestOptions { IfMatchEtag = record.ETag }, cancellationToken);
                Log("relay-retry", "error", $"RELAY     carrier call failed: {failure}. Outbox stays Pending; trying again.", record);
                continue;
            }

            record.Status = "Published";
            record.LabelId = label.LabelId;
            record.Replayed = replayed;
            record.PublishedAt = DateTimeOffset.UtcNow;
            await container.ReplaceItemAsync(record, record.Id, new PartitionKey(record.OrderId),
                new ItemRequestOptions { IfMatchEtag = record.ETag }, cancellationToken);

            Log("relay-done", "ok",
                $"RELAY     outbox {record.OperationId} Published: label {label.LabelId}" +
                (replayed ? $" ({LabDefaults.ReplayedHeader}: the carrier recognised the key and returned the original)" : string.Empty),
                record, label.LabelId);
        }
    }

    private void Log(string kind, string level, string text, OutboxRecord record, string? labelId = null)
    {
        logger.LogInformation("{Line}", text);
        sink.Emit(new LabEvent
        {
            Source = "relay",
            Kind = kind,
            Level = level,
            Text = text,
            OperationId = record.OperationId,
            LabelId = labelId,
            At = DateTimeOffset.Now
        });
    }
}
