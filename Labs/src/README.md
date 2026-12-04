# Lab app versions: maintainer notes

This folder holds the **canonical solution code** for the four versions of the Northstar Parts order service. Attendees do not work here: the per-lab `start` and `solution` folders are generated from these versions by `..\scripts\New-LabFolders.ps1`. Fix a bug here, once, and regenerate.

| Folder | Version | Solution for | Adds |
| --- | --- | --- | --- |
| `v0` | naive | Lab 1 (no edits) | Reserve with `Reserved += 1`, call the carrier with no key, abandon on failure |
| `v1` | identity | Lab 2 | `OrderDecider`: inbox, expected version, one transactional batch. The handler still calls the carrier directly |
| `v2` | outbox | Lab 3 | Outbox record in the same batch; `OutboxRelay` calls the carrier with an `Idempotency-Key`. The handler no longer calls the carrier |
| `v3` | recovery | Lab 4 | `Reconciler` in the web app: reconcile, plan, guarded and recorded repair |

Each folder is a complete app (`Lab.Shared`, `Lab.Functions`, `Lab.Carrier`, `Lab.Web`) with its own `Northstar.Labs.slnx`. Project names are the same in every version, so a generated `start` folder looks the same as the one before it. Run one with `..\Start-Lab.ps1 -Version v1`.

## Generating the lab folders

```powershell
.\scripts\New-LabFolders.ps1 -Build      # from the Labs folder
```

| Lab folder | Generated from | `start` | `solution` |
| --- | --- | --- | --- |
| `Lab1-BreakIt` | `v0` | a copy (no edits in Lab 1) | none |
| `Lab2-Identity` | `v1` | Lab 2 regions replaced by TODOs and starter code | Lab 2 markers removed |
| `Lab3-Outbox` | `v2` | the same, for Lab 3 | the same, for Lab 3 |
| `Lab4-Reconcile` | `v3` | the same, for Lab 4 | the same, for Lab 4 |

The generator overwrites `start` and `solution`, skips `bin`, `obj` and `appsettings.local.json`, fails if any `LAB:` marker is left over, and writes `hints\solution.diff` (the last rung of `Get-Hint.ps1`). `hints\1-where.md` and `hints\2-what.md` are written by hand and kept. Commit the generated folders: attendees clone them. After changing anything in `src`, regenerate and commit both together, and `git diff` shows exactly what attendees will see change.

## What is shared and what is not

- **Carrier** (`Lab.Carrier`): identical in v1, v2 and v3. It honours `Idempotency-Key`, supports `POST /labels/{id}/cancel` and `/admin/seed` for Lab 4, and has an armable stall fault (`POST /admin/fault?fault=CommitThenDelay`). v0 keeps the Phase 1 carrier, which takes the fault as a request header.
- **Web UI** (`Lab.Web/wwwroot`): identical in v1, v2 and v3. The buttons come from `GET /api/config`, and each panel appears only when the state has data for it (outbox from v2, recovery from v3). v0 keeps its Phase 1 UI.
- **State** (`Lab.Web/StateReader.cs`): returns every document in the order's partition, grouped by type, plus the carrier's labels. `GET /api/state` serves it, and the check scripts will read it. v3 adds `reconcile`, `plan`, `repairs` and `repairAudit`.
- **Faults**: v1 to v3 inject `PostCommitAbandon` on the first delivery only, and only after an accepted decision. The carrier stall is armed by the web app before it sends the message.
- **Order and operation**: Reset seeds order `NS-10482` at version 3. The real operation is `Ship:NS-10482:v3` (expected version 3); the stale one is `Ship:NS-10482:v2` (expected version 2). The Lab 4 incident is seeded at version 7, matching Demo 4.

## `LAB:` markers

The code an attendee writes is marked in the solution, so the `start` folder can be generated and the two can never drift apart.

```csharp
// LAB: begin 2.2 Is the order at the version this command expects? If not, the command is stale.
var stale = command.ExpectedVersion != versionBefore;      // solution code: removed in start
// LAB: start
//> var stale = false;                                     // starter code: uncommented in start
// LAB: end
```

- `// LAB: begin <lab>.<step> <title>` opens a region. The step id says which lab it belongs to; the generator only touches regions of the lab it is generating, and the regions of earlier labs are already resolved in the later versions.
- `// LAB: start` is optional. Lines after it, written as `//> code`, are the **starter code**: commented out in the solution, uncommented in `start`. Use it wherever removing the solution would not compile, or would not behave like the previous version.
- `// LAB: end` closes the region.
- In `start`, the region becomes `// TODO Lab <step>: <title>` and a pointer to the hint script, followed by the starter code.

Every generated `start` and `solution` compiles (`-Build` checks it). The Lab 2 start gives two expected warnings, an unused `decider` and unreachable code, which disappear once the TODOs are done.

### Regions by lab

| Lab | Step | File (in the version folder) | What the attendee writes | Starter behaviour |
| --- | --- | --- | --- | --- |
| 2 | 2.1 | `v1/Lab.Functions/OrderDecider.cs` | Inbox check: an existing inbox record means DUPLICATE | none |
| 2 | 2.2 | same | Expected-version guard: REJECTED_STALE | `stale = false` |
| 2 | 2.3 | same | One transactional batch: order (ETag guard) + `Inbox(...)` + `Audit(...)`, with conflict retry (about 20 lines; the record builders are provided) | v0 naive replace |
| 2 | 2.4 | `v1/Lab.Functions/ShipOrderFunction.cs` | Route the command through the decider | v0 inline `Reserved += 1` |
| 3 | 3.1 | `v2/Lab.Functions/OrderDecider.cs` | Create the outbox record in the same batch | none (no outbox, so no label) |
| 3 | 3.2 | `v2/Lab.Functions/OutboxRelay.cs` | `Idempotency-Key` from the operation ID | no key |
| 4 | 4.1 | `v3/Lab.Web/Reconciler.cs` | Plan: units to release, label to keep, labels to cancel | empty plan |
| 4 | 4.2 | same | A recorded repair is a retry: duplicate or resume | none |
| 4 | 4.3 | same | Refuse a plan made against an older order version | none |
| 4 | 4.4 | same | One batch: order (ETag guard) + repair record + audit, `RepairBatchFailedAsync` on failure, then the carrier side (the record, the audit entry and the failure handling are provided) | naive replace, then cancel |

## Expected results (what `Check-Lab.ps1` checks)

After **Reset** each time. "Labels" means active labels at the carrier.

| Scenario | v0 | v1 | v2 | v3 |
| --- | --- | --- | --- | --- |
| Send clean | Reserved 1, L-901 | Reserved 1, v4, L-901 | Reserved 1, v4, L-901 (outbox Published) | as v2 |
| Abandon after commit | **Reserved 2**, L-901 | Reserved 1; ACCEPTED then DUPLICATE; L-901 | as v1 | as v2 |
| Carrier stalls | **Reserved 2, L-901 + L-902** | Reserved 1, **L-901 + L-902** (the label problem remains) | Reserved 1, L-901 only; outbox 2 attempts, second one `Idempotent-Replayed` | as v2 |
| Same operation x5 | n/a | Reserved 1; 1 ACCEPTED + 4 DUPLICATE; L-901 | as v1 | as v2 |
| Stale command | n/a | Reserved 0, v3; REJECTED_STALE; no label | as v1 | as v2 |
| Incident, reconcile, plan, repair, repair again, reconcile | n/a | n/a | n/a | MISMATCH, then Completed, then DUPLICATE, then CONSISTENT: Reserved 1, v8, L-902 Cancelled, one repair record |

And the `start` folders, before the attendee's edits:

| Lab start | What the attendee sees |
| --- | --- |
| Lab 2 | Behaves like v0 for the reservation: abandon and stall both reach Reserved 2 (stall also gives L-901 + L-902); duplicates reach Reserved 5 |
| Lab 3 | Decisions work, but no label is ever created (nothing calls the carrier) until 3.1; with 3.1 and without 3.2, a stall still creates L-901 and L-902 |
| Lab 4 | The plan is empty, so a repair changes nothing but the version. After 4.1, applying the repair twice releases twice (Reserved 0, v9), and there is no repair record; reconcile still says MISMATCH |

## What `Check-Lab.ps1` runs

| Lab | It runs | PASS when |
| --- | --- | --- |
| 0 | Tool versions, Docker, emulator ports, then `/api/status` and `/api/state` of the running app | Everything is there and the web client shows NS-10482 |
| 1 | Nothing: it reads the current state, then asks for a one-line answer (or `-Answer`) | Reserved > Requested, at least two labels, and the answer names the reservation or the carrier call |
| 2 | Reset + duplicates, reset + abandon, reset + stale | Reserved 1 with 1 ACCEPTED + 4 DUPLICATE; Reserved 1 at v4; Reserved 0 at v3 with REJECTED_STALE |
| 3 | Reset + clean, then (only if an outbox record exists) reset + stall | One label and outbox Published; then one label, 2 attempts, `replayed` true |
| 4 | Incident, reconcile, plan, repair, repair, reconcile | MISMATCH; plan 1 / L-901 / L-902; Completed; Duplicate; one Completed repair record; CONSISTENT with Reserved 1, L-901 Active, L-902 Cancelled |

Each check first confirms the running app is the right version (`/api/config` `version`) and, for Labs 2 to 4, that all four pills are green. A scenario waits for the first change, then a minimum time (longer for the stall), then until nothing has changed for 2.5 seconds. Step 4.3 (stale plan) is not covered: nothing in the scenario moves the order between plan and repair.

The outbox record has a `replayed` field (v2 and v3), set when the carrier answered `Idempotent-Replayed`, so the check can see it in the stored state.

## Verification (2026-11-30, against the emulators)

| Run | Result |
| --- | --- |
| Every solution row in the expected-results table (v1 to v3) | As specified (Phase 2) |
| `Check-Lab -Lab 2` on `Lab2-Identity\solution` / `start` | PASS / FAIL 3 of 4 (Reserved 5, Reserved 2, Reserved 1) |
| `Check-Lab -Lab 3` on `solution` / `start` / start + 3.1 only | PASS / FAIL (no outbox) / FAIL (2 labels, keys "(none)", not replayed) |
| `Check-Lab -Lab 4` on `solution` / `start` / start + 4.1 only | PASS / FAIL 4 of 7 (empty plan, no record) / FAIL 3 of 7 (Reserved 0, no record) |
| `Check-Lab -Lab 1` on `Lab1-BreakIt\start` straight after reset / after the stall | FAIL / PASS |
| `Check-Lab -Lab 0` with the Lab 1 app running | PASS |
| `Check-Lab -Lab 2` against the v0 app | FAIL: wrong version, with the command to start Lab 2 |
| `Start-Lab -Lab 2` (windows), then `Check-Lab -Lab 2` | Runs; FAIL as expected for `start` |
| `Get-Hint -Lab 3` three times, `-Level`, `-Reset` | Ladder 1, 2, diff; progress kept in `.hint-progress.json` (git-ignored) |
| Phase 4: the `csharp` blocks of each `LAB.md`, applied as written to a copy of `start`, then `Check-Lab` | Labs 2, 3 and 4 PASS, with no compiler warnings |
| Phase 4: `Start-Lab -Lab 1`, then `Start-Lab -Lab 2` (replaces the running app), then `Stop-Lab` | Switches cleanly; all three ports free afterwards |

## One page address for every lab

Every lab serves its page at <http://localhost:7403>, and Lab 1's page (v0) has its buttons in the HTML while Labs 2 to 4 build theirs from `/api/config`. A tab left open across a switch would show the old page, so `app.js` polls `/api/config` and reloads when `version` changes, and the static files are sent with `Cache-Control: no-cache`. If you add a version, give it a `version` in `/api/config`.

## Lab guides

Each `LabN-*/LAB.md` is the attendee's page: goal, time box, pass condition, a one-minute "see the problem", the edits in a sensible order (each with its code under "Show the code"), run and check, hints and a stretch. The code in the guides must match the solution: after changing a `LAB:` region, update the guide and its `hints\2-what.md`, then re-run the guide test (apply each guide's code blocks to a copy of `start` and run `Check-Lab`).