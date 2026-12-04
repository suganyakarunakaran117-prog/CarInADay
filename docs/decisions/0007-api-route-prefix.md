# 0007 — The API lives under /api (no version segment)

**Status:** Accepted · 2026-12-04

**Decision.** The build prompt lists the endpoints under `/api/...` and `/auth/...`, so we follow it and do not use `/api/v1`. The OpenAPI document is versioned as `v1` (`/openapi/v1.json`). A breaking change would add `/api/v2` alongside the current routes.
