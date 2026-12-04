# 0010 — SQL Server LocalDB instead of an Aspire SQL container

**Status:** Accepted · 2026-12-04

**Context.** The build machine has no Docker.

**Decision.** The API and the seed tool use SQL Server LocalDB with Windows integrated authentication, so the connection string contains no secret. Aspire orchestrates the API and the dashboard. Schema changes are applied explicitly with `dotnet ef database update`, never when the app starts. Integration tests create a uniquely named LocalDB database and drop it afterwards (`CARDB_TEST_SERVER` overrides the server).
