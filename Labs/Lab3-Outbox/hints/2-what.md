3.1  OrderDecider.cs: add the outbox record to the same batch as the order change, so both commit or neither does:
       batch.CreateItem(new OutboxRecord
       {
           Id = $"outbox:{command.OperationId}",
           OrderId = command.OrderId,
           OperationId = command.OperationId
       });

3.2  OutboxRelay.cs: the key must be the same on every attempt for the same operation, so build it from the
     operation, not from a Guid or the time:
       var key = record.OperationId;
       request.Headers.Add(LabDefaults.IdempotencyKeyHeader, key);

Stretch: change the key to DateTime.UtcNow.Ticks.ToString(), press R then 3, and watch L-902 come back.
