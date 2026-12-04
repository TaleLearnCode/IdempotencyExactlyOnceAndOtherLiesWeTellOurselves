Service Bus delivered the same message twice. That is allowed: it promises at least once, not exactly once.

The handler then did two things a second time:

- `ShipOrderFunction.cs`, the reservation: `order.Reserved += command.Quantity`. It adds again on every delivery,
  because nothing records that this message (or this operation) was already handled.
- `ShipOrderFunction.cs`, the carrier call: every attempt sends a new request ID, so the carrier cannot tell that the
  second request is a repeat of the first, and creates L-902.

Your one-line answer can be as short as "the stock reservation and the carrier call".
Then run: `.\Check-Lab.ps1 -Lab 1`
