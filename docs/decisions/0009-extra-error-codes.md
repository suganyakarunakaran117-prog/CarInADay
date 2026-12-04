# 0009 — Two error codes added to the catalogue

**Status:** Accepted · 2026-12-04

**Decision.** In addition to the supplied catalogue:
- `422 car.field-locked`: an attempt to edit a field that the current status does not allow, for example the title after the CAR is opened.
- `422 car.read-only`: an attempt to change a Closed or Cancelled CAR, or its attachments.
- `400 auth.csrf`: a missing or invalid antiforgery token.

All errors are RFC 9457 ProblemDetails with `code` and `traceId`. They never include stack traces.
