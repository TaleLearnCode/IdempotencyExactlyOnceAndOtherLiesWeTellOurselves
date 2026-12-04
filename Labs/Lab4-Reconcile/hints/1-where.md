One file: Lab4-Reconcile\start\Lab.Web\Reconciler.cs. Search for "TODO Lab 4".

- PlanAsync:
    4.1  the plan is empty: nothing to release, nothing to keep, nothing to cancel.
- RepairAsync:
    4.2  before anything else: has this RepairId been recorded already?
    4.3  before changing the order: is it still at the version the plan was made against?
    4.4  the write: a naive replace, no repair record, then cancel the labels.

Do 4.1 first: without a plan, the repair has nothing to do. The helpers TryReadRepairAsync, DuplicateOrResumeAsync,
RejectStaleAsync, RepairBatchFailedAsync and CompleteCarrierSideAsync are already there.
Use the buttons in order: I (seed incident), C (reconcile), P (plan), A (apply), A again, C.
Check with: .\Check-Lab.ps1 -Lab 4
