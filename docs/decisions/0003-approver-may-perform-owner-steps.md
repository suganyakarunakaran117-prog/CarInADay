# 0003 — An approver may perform owner steps

**Status:** Accepted · 2026-12-04

**Context.** The roles are inherited (Approver ⊇ Owner ⊇ Initiator). The workflow table says only "the assigned owner" for T2–T5.

**Decision.** Steps T2–T5 can be performed by the assigned owner **or** by any approver, for example when the owner is absent. Other owners get `403 workflow.forbidden`. Approval steps (T6 Close, T7 Reject) need the Approver role. T8 Cancel can be done by the creator or an approver.

**Tests.** `WorkflowContractTests` (wrong owner → forbidden; approver → allowed).
