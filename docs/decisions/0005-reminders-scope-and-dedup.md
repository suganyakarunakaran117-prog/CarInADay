# 0005 — Reminder scope and dedup keys

**Status:** Accepted · 2026-12-04

**Decision.** Reminders consider only CARs that are not Draft, Closed or Cancelled. A Draft has no commitment yet. *Due soon* is sent once, 3 days before the due date, and its key includes the due date, so changing the due date re-arms it. *Overdue* is sent once per day, to the owner, plus the approver when severity is High or Critical. There is one Teams digest per day. Dates are evaluated in the plant time zone (`Plant:TimeZone`, default UTC). If the app starts after the reminder time, it catches up.
