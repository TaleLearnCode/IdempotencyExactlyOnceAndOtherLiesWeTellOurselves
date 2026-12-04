Two files in Lab3-Outbox\start\Lab.Functions. Search for "TODO Lab 3".

- OrderDecider.cs, inside the `if (!stale)` block of the batch:
    3.1  nothing records that a label still has to be created.
- OutboxRelay.cs, where it builds the POST /labels request:
    3.2  `string? key = null;` so the carrier sees every attempt as a new request.

The handler no longer calls the carrier at all. The relay reads Pending outbox records and calls the carrier for them.
Check with: .\Check-Lab.ps1 -Lab 3
