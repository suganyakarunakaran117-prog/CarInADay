# 0004 — The attachment limit counts active files only

**Status:** Accepted · 2026-12-04

**Decision.** At most 20 **active** attachments per CAR. Soft-deleted attachments do not count. Their history rows stay in place, and so do their files (for the audit). The 21st upload is rejected with `422 file.limit-reached` before any bytes are stored. Attachments cannot be added to or removed from a CAR that is Closed or Cancelled (`422 car.read-only`).
