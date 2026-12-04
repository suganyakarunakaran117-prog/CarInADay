# CAR in a Day — Corrective Action Request management (local MVP)

A quality engineer can raise a CAR, attach evidence, assign an owner and approver, and move it through a
server-enforced workflow to closure, with a full audit trail, email/Teams notifications via an outbox,
due-soon/overdue reminders and a dashboard. **Runs on a developer machine only, with synthetic
"Acme Rockets" data.**

| Layer | Tech |
|---|---|
| API | ASP.NET Core (.NET 10 / C# 14), Minimal APIs, OpenAPI at `/openapi/v1.json` |
| Data | EF Core 10 Code First → SQL Server LocalDB (sequence for CAR numbers, `rowversion` concurrency) |
| Sign-in | ASP.NET Core Identity, **local username + password**; application-managed roles |
| UI | Angular 20 (standalone components, signals, reactive forms), typed client generated from OpenAPI |
| Tests | xUnit (domain, adapters), WebApplicationFactory + LocalDB (integration), Playwright (UI) |
| Ops | .NET Aspire AppHost, OpenTelemetry → Aspire dashboard / Application Insights, health checks |

## Repository layout

```
src/Car.Domain            Aggregate, table-driven workflow (CarWorkflow), field policy, attachment & notification rules, history mapping
src/Car.Application       Use cases (CarService, AttachmentService, ReminderService, DashboardService), ports, DTOs, notification composer
src/Car.Infrastructure    EF Core (DbContext, repositories, unit of work, domain-event interceptor → history + outbox),
                          local file store, file-signature inspector, email/Teams adapters, outbox dispatcher, reminder job, seed importer
src/Car.Api               Composition root: endpoints, auth, CSRF, ProblemDetails, OpenAPI
src/Car.SeedImport        Dev-only bootstrap CLI: provision synthetic users/roles, import data/car-seed.csv
src/Car.AppHost           .NET Aspire local orchestration (API + dashboard)
src/Car.ServiceDefaults   OpenTelemetry, health endpoints, HTTP resilience
client/car-web            Angular app (+ Playwright e2e)
tests/                    Car.Domain.Tests, Car.Application.Tests, Car.Api.IntegrationTests
docs/                     decisions/, api/openapi-v1.json, testing/, sql/
data/car-seed.csv         The 20 supplied synthetic CAR snapshots
```

## Prerequisites

- .NET 10 runtime + an SDK that targets `net10.0` (10.0.1xx or later; `global.json` rolls forward)
- SQL Server **LocalDB** (`sqllocaldb info` should list `MSSQLLocalDB`) — no Docker required
- Node.js 22 + npm (Angular CLI is installed locally by `npm ci`)
- A trusted ASP.NET Core HTTPS dev certificate: `dotnet dev-certs https --trust`
- **Encrypted disk** for attachments (BitLocker or equivalent). Attachments are written under
  `src/Car.Api/.car-data/attachments` by default; change `AttachmentStorage:RootPath` to point at an
  encrypted volume if your system drive isn't encrypted.

## First-time setup (repeatable)

Run from the repository root (PowerShell shown; Bash works the same).

```powershell
# 1. Tools and packages
dotnet tool restore                      # dotnet-ef (pinned in dotnet-tools.json)
dotnet build CarInADay.sln
cd client/car-web; npm ci; cd ../..

# 2. Database: start LocalDB and apply the source-controlled migrations (explicit step, never at app startup)
sqllocaldb start MSSQLLocalDB
dotnet ef database update -p src/Car.Infrastructure -s src/Car.Api

# 3. Synthetic users and roles (password is chosen by you at run time and never stored in the repo)
$env:CAR_SEED_PASSWORD = Read-Host "Choose a password for the synthetic users (min 12 chars)"
dotnet run --project src/Car.SeedImport -- users provision

# 4. Import the 20 synthetic CAR snapshots (safe to re-run: never overwrites, sends no notifications)
dotnet run --project src/Car.SeedImport -- import
```

The connection string in `appsettings.Development.json` uses LocalDB with Windows integrated
authentication, so it contains no secret. To use another SQL Server, put the connection string in user
secrets: `dotnet user-secrets set "ConnectionStrings:CarDb" "<value>" --project src/Car.Api` (and the same for
`src/Car.SeedImport`), or set `CARDB_CONNECTION` for `dotnet ef`.

### Users and roles

`users provision` creates these synthetic accounts (all `@acme.test`, matching the seed CSV aliases):

| Account | Role |
|---|---|
| `initiator-a`, `initiator-b` | `Car.Initiator` |
| `owner-a`, `owner-b`, `owner-c` | `Car.Owner` (includes Initiator) |
| `approver-a`, `approver-b` | `Car.Approver` (includes Owner and Initiator) |
| `norole` | signed in, no CAR role → 403 |

Roles are granted only by this protected dev tool (an administrator action), never by users:

```powershell
dotnet run --project src/Car.SeedImport -- users grant someone@acme.test Car.Owner
dotnet run --project src/Car.SeedImport -- users revoke someone@acme.test Car.Owner
dotnet run --project src/Car.SeedImport -- users list
```

The seed tool refuses to run unless `DOTNET_ENVIRONMENT=Development` (set by its launch profile).

## Run locally

Either with Aspire (API + dashboard with traces/logs/metrics):

```powershell
dotnet run --project src/Car.AppHost        # dashboard URL with login token is printed
```

or the API alone:

```powershell
dotnet run --project src/Car.Api --launch-profile https     # https://localhost:7180
```

Then the UI (proxies `/api`, `/auth`, `/health`, `/openapi` to the API, so cookies stay same-origin):

```powershell
cd client/car-web; npm start                 # https://localhost:4200
```

Smoke test: `https://localhost:7180/health` (liveness) and `https://localhost:7180/health/ready`
(database, attachment store, notification outbox). Then sign in at `https://localhost:4200` as
`initiator-a@acme.test`.

Data persists in the LocalDB database `CarInADay` and in `src/Car.Api/.car-data/` between runs. To start
over: `dotnet ef database drop -p src/Car.Infrastructure -s src/Car.Api`, delete `.car-data`, and repeat setup
steps 2–4.

## Notifications (outbox, redirect, providers)

- Business actions write `OutboxMessages` rows **in the same transaction** as the CAR change and its history.
  A single background `OutboxDispatcher` sends them with exponential back-off (8 attempts, max 1 h delay).
  A sender failure never fails or rolls back the user's action. Delivery is at-least-once.
- **Non-production redirect:** outside `Production`, every email goes to `Notifications:RedirectAllEmailTo`
  (`car-test-mailbox@acme.test` in Development). If it is missing, sending fails closed and messages stay queued.
- Messages contain only number, title, severity, status, due date, what changed and a link — never the
  description, root cause, other long text, comments or attachments.
- **Providers:**
  - `EmailProvider: File` (default) writes each email as HTML into `src/Car.Api/.car-data/notifications/email/`
    — the local "test mailbox" for the demo.
  - `EmailProvider: Acs` sends through Azure Communication Services using `DefaultAzureCredential`
    (sign in with `az login` as your approved developer identity). Configure the non-secret endpoint and the
    Azure-managed sender address in user secrets:
    ```powershell
    dotnet user-secrets set "Notifications:EmailProvider" "Acs" --project src/Car.Api
    dotnet user-secrets set "Notifications:Acs:Endpoint" "https://<resource>.communication.azure.com" --project src/Car.Api
    dotnet user-secrets set "Notifications:Acs:SenderAddress" "DoNotReply@<id>.azurecomm.net" --project src/Car.Api
    dotnet user-secrets set "Notifications:RedirectAllEmailTo" "<your allow-listed test mailbox>" --project src/Car.Api
    ```
  - Teams: Adaptive Cards are built and written to `.car-data/notifications/teams/`. The Microsoft 365
    Agents SDK sender is **not implemented yet** (no approved bot registration available) — see
    [decision 0006](docs/decisions/0006-teams-sender-pending-bot.md).
- **Reminders:** `ReminderJob` runs daily at `Plant:ReminderTime` (07:00) in `Plant:TimeZone`, and catches up on
  start-up if that time has passed. Due-soon (3 days before, owner) and overdue (daily; owner, plus approver for
  High/Critical) emails, and one daily Teams digest. Dedup keys include the date, so re-runs never duplicate.
  Reminders only run while the app and machine are running.
- **Demo helpers (Development only, approvers only):** `POST /api/dev/reminders/run?date=2026-12-20` runs the
  reminder pass "as of" a date (fake clock), `POST /api/dev/outbox/dispatch` sends queued messages now.

## Observability

- `APPLICATIONINSIGHTS_CONNECTION_STRING` (user secrets or environment variable, never committed) enables the
  Azure Monitor exporter: requests, exceptions, dependencies (SQL, ACS) and the `Car.Notifications` metrics
  (`sent`, `failed_attempts`, `exhausted`).
- Under Aspire, telemetry also flows to the local Aspire dashboard.
- `/health/ready` reports **Degraded** when notifications have exhausted their retries or the oldest unsent
  message is older than 15 minutes.

## Tests

```powershell
dotnet test CarInADay.sln          # needs LocalDB; integration tests create and drop their own database
```

| Suite | What it covers |
|---|---|
| `Car.Domain.Tests` | Every allowed and forbidden transition (8×8 matrix), wrong role/owner, required fields, due-date boundary, field editability, attachment limits/permissions, notification rule table, audit mapping |
| `Car.Application.Tests` | File signature checks (renamed .exe, macro docs, zip-as-docx…), notification content has no long text, redirect decorator, retry back-off, file store limits and path traversal |
| `Car.Api.IntegrationTests` | Endpoint security (every `/api/*` route discovered at run time → 401 anonymous, 403 no role), CSRF, full lifecycle by three roles, 409 concurrency, CAR numbers after seed + concurrency, idempotency, attachments (5 MB ok, 25 MB boundary, 30 MB → 413, .exe/renamed → 415, no-role download → 403, soft delete + audit, 20-file limit, closed read-only), outbox recipients/dedup/redirect, email outage + retry, reminders with a fake clock, append-only history (DB trigger + EF guard), seed import idempotency, real Identity sign-in |

UI automation (API running + users provisioned):

```powershell
cd client/car-web
npx playwright install chromium        # once
$env:CAR_E2E_PASSWORD = "<the password you chose in setup step 3>"
npm run e2e
```

Test plan and requirement traceability: [docs/testing/test-plan-and-traceability.md](docs/testing/test-plan-and-traceability.md).

## API contract

OpenAPI is generated from code and published at `/openapi/v1.json` (anonymous in Development only). A
snapshot is committed at [docs/api/openapi-v1.json](docs/api/openapi-v1.json); the Angular types in
`client/car-web/src/app/core/api/openapi.generated.ts` are generated from it with `npm run gen:api`.

Error responses are RFC 9457 ProblemDetails with a stable `code`:
`auth.required` 401 · `auth.no-role` 403 · `workflow.forbidden` 403 · `car.not-found` 404 ·
`workflow.fields-missing` 400 · `workflow.illegal-transition` 422 · `car.field-locked` 422 · `car.read-only` 422 ·
`car.concurrency` 409 · `file.too-large` 413 · `file.type-not-allowed` 415 · `file.limit-reached` 422 ·
`auth.csrf` 400 · `server.error` 500.

## Decisions

See [docs/decisions](docs/decisions/) — interpretations of unclear requirements are recorded there and tested.

## Known gaps / Day-2 backlog

- Teams posting via the Microsoft 365 Agents SDK (cards are built; sender pending bot registration).
- Comments on CARs (FR-06, Should) and audit-pack export (FR-23/FR-58, Should) are not implemented.
- ACS email is implemented but was not exercised against a live ACS resource in this build.
- The least-privilege SQL login script ([docs/sql/least-privilege-app-login.sql](docs/sql/least-privilege-app-login.sql)) is
  optional locally; the append-only trigger protects history regardless of the account.
