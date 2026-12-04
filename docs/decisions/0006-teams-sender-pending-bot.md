# 0006 — Teams sender pending bot registration

**Status:** Accepted (temporary) · 2026-12-04

**Context.** Posting to a Teams channel through the Microsoft 365 Agents SDK needs an approved bot or app registration. None was available on the build day.

**Decision.** Adaptive Card 1.5 payloads are composed and queued exactly as they would be in production. The `ITeamsSender` stand-in writes them as JSON files to `.car-data/notifications/teams/`. No webhooks are used.

**Follow-up.** Implement `AgentsSdkTeamsSender` behind the same port once a registration is approved. The notification rules, outbox and tests stay as they are.
