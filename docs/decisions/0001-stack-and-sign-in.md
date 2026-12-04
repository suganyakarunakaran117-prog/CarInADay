# 0001 — Stack and sign-in

**Status:** Accepted · 2026-12-04

**Context.** The guidelines require .NET 10, Angular, SQL Server and EF Core, all running only on a developer machine. No approved Entra ID app registration was available on the build day.

**Decision.** Sign-in uses ASP.NET Core Identity with a local username and password (minimum 12 characters; lockout after 5 failures for 15 minutes). The session is an HttpOnly, Secure, SameSite=Strict cookie (`__Host-car-session`). Every unsafe request carries an antiforgery token (XSRF-TOKEN cookie, sent back in the `X-XSRF-TOKEN` header). Roles (`Car.Initiator`, `Car.Owner`, `Car.Approver`) are stored in the app's own tables. They are reloaded from the database on every request, so a revoked role takes effect immediately. Only the dev seed tool assigns roles.

**Consequences.** There are no tokens in browser storage. Switching to Entra ID later means replacing the authentication scheme and the claims transformation; the endpoints and the domain stay the same. Passwords for the synthetic users are chosen at run time (`CAR_SEED_PASSWORD`) and are never stored in the repository.
