4.1  From the reconcile result (Last):
       var release = Math.Max(0, Last.Reserved - Last.Requested);
       var preserve = Last.ActiveLabelIds.FirstOrDefault();
       var cancel = Last.ActiveLabelIds.Skip(1).ToList();

4.2  var existing = await TryReadRepairAsync(plan.RepairId);
     if (existing is not null) return await DuplicateOrResumeAsync(existing);

4.3  if (order.Version != plan.ExpectedVersion) return await RejectStaleAsync(plan, order.Version);

4.4  `record` and `audit` are already built above the TODO. Replace the naive repair with:
       var batch = Orders.CreateTransactionalBatch(Pk)
           .ReplaceItem(order.Id, order, new TransactionalBatchItemRequestOptions { IfMatchEtag = read.ETag })
           .CreateItem(record)
           .CreateItem(audit);
       using var response = await batch.ExecuteAsync();
       if (!response.IsSuccessStatusCode) return await RepairBatchFailedAsync(response, plan, before);
       await CompleteCarrierSideAsync(record);
       return new RepairOutcome("Completed", "Repair completed.");
     CompleteCarrierSideAsync cancels the labels with key {repairId}:{labelId} and marks the record Completed. If you
     stop between the batch and that call, the next attempt finds a Committed record and resumes it (4.2).

The full code for every step is in LAB.md, under "Show the code".
