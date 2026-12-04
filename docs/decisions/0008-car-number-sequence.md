# 0008 — CAR numbers from a SQL sequence

**Status:** Accepted · 2026-12-04

**Decision.** Numbers have the form `CAR-{year}-{seq:D4}`. They come from one global SQL Server sequence (`CarNumberSequence`), so concurrent creates never collide; a unique index backs this up. The counter does not reset each year, and a failed create can leave a gap. Both are acceptable for an audit trail. After the seed import, the sequence is moved past the highest imported number.

**Tests.** `WorkflowApiTests.Car_numbers_continue_after_the_seed_and_are_unique_under_concurrency`.
