2.4  ShipOrderFunction.cs: replace the starter block with one call
       var decision = await decider.DecideAsync(command, message.MessageId, message.DeliveryCount, context.InvocationId, cancellationToken);

2.2  var stale = command.ExpectedVersion != versionBefore;

2.1  OrderDecider.cs: if TryReadInboxAsync(container, command.OperationId, partitionKey, cancellationToken) finds a
     record, write an audit entry with Outcomes.Duplicate and return without touching the order:
       await container.CreateItemAsync(
           Audit(command, Outcomes.Duplicate, messageId, deliveryCount, invocationId, versionBefore, versionBefore),
           partitionKey, cancellationToken: cancellationToken);
       return new Decision(Outcomes.Duplicate, versionBefore, versionBefore, order);

2.3  Replace the naive ReplaceItemAsync and its return with one transactional batch:
       var batch = container.CreateTransactionalBatch(partitionKey);
       if (!stale) { change Reserved, Version, UpdatedAt; batch.ReplaceItem(order.Id, order, ... IfMatchEtag = read.ETag); }
       batch.CreateItem(Inbox(command, outcome, messageId, versionBefore, versionAfter));
       batch.CreateItem(Audit(command, outcome, messageId, deliveryCount, invocationId, versionBefore, versionAfter));
       using var response = await batch.ExecuteAsync(cancellationToken);
     Success: return the decision. Conflict (the inbox record exists) or PreconditionFailed (the order changed under
     you): `continue`, so the loop re-reads and lands on DUPLICATE. Anything else: throw.

The full code for every step is in LAB.md, under "Show the code".
