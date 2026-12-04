Two files in Lab2-Identity\start\Lab.Functions. Search for "TODO Lab 2".

- OrderDecider.cs, DecideAsync:
    2.1  before deciding: has this operation been seen before?
    2.2  the stale check: `var stale = false;`
    2.3  the write: it still does the v0 naive replace.
- ShipOrderFunction.cs, Run:
    2.4  the handler reserves directly instead of asking the decider.

Do 2.4 first, so your other edits are actually called. Helpers you can use are already in OrderDecider.cs:
TryReadInboxAsync(...), Inbox(...) and Audit(...).
Check with: .\Check-Lab.ps1 -Lab 2
