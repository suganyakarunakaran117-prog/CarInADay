# Test plan and requirement traceability

## Strategy

| Level | Project | Runs against | Purpose |
|---|---|---|---|
| Domain unit | `tests/Car.Domain.Tests` | Pure C# | Workflow table, permissions, field rules, attachment rules, notification rule table, audit mapping |
| Adapter unit | `tests/Car.Application.Tests` | Temp folders, fakes | File signature inspection, local file store, notification composer, redirect decorator, retry back-off |
| API integration | `tests/Car.Api.IntegrationTests` | `WebApplicationFactory` + a throw-away LocalDB database, a fake clock (2026-12-04 09:00 UTC), fake email/Teams senders, real Identity | Security, workflow end to end, concurrency, attachments, outbox, reminders, audit immutability, seed |
| UI e2e | `client/car-web/e2e` (Playwright) | Running API + Angular dev server, provisioned synthetic users | Demo script in the browser, no-access page |

Rules: synthetic `@acme.test` data only; no live email or Teams sends (fakes or the file drop); no secrets in tests (the integration password is generated at run time); boundaries are tested on both sides (due date today/yesterday, 25 MiB / 25 MiB + 1, 20/21 attachments).

Run: `dotnet test CarInADay.sln` (all .NET levels), then `npm run e2e` in `client/car-web` with `CAR_E2E_PASSWORD` set.

## Traceability

| Requirement | Tests |
|---|---|
| FR-01 / US-01 Create CAR, required fields, Draft | `FR01_US01_Create_requires_...`, `FR01_Create_records_the_initiator_and_starts_in_Draft`, `US01_Missing_required_field_is_reported_and_nothing_is_saved`, e2e demo |
| FR-02 Creator edits Draft | `FR02_Only_the_creator_edits_a_Draft_and_changes_are_audited` |
| FR-03 Reassign owner (Approver only, owner role) | `FR03_Only_an_approver_reassigns_the_owner_and_it_is_audited`, `FR03_Approver_reassigns_owner_only_to_a_user_with_the_owner_role`, `Owner_reassignment_notifies_the_new_owner` |
| FR-04 Field editability by status | `FR04_*` (domain), `FR04_Field_cannot_be_edited_outside_its_status` |
| FR-05 Optimistic concurrency → 409 | `FR05_Concurrent_edit_second_save_gets_409_reload_and_nothing_is_overwritten` |
| FR-10 Workflow T1–T8, illegal → 422 | `FR10_State_machine_table_matches_the_requirements_exactly`, `FR10_Any_transition_not_in_the_table_is_rejected_even_for_an_approver`, `Illegal_transition_returns_422_and_missing_field_returns_400`, `Closed_and_Cancelled_are_final` |
| FR-11 Only allowed actions offered | `FR11_Available_transitions_depend_on_the_user` (domain), `FR11_Detail_only_offers_the_actions_this_user_may_take` (API) |
| FR-12 Reject/cancel need a comment | `T7_FR12_Reject_requires_a_comment_...`, `FR12_Cancel_requires_a_comment_and_cancelled_is_final` |
| US-02 Due date not in the past | `T1_US02_Due_date_in_the_past_is_rejected_with_a_reason`, `T1_Due_date_today_is_accepted_boundary`, `US02_Opening_with_a_past_due_date_...` |
| US-03 Only the assigned owner (or approver, decision 0003) | `US03_*` (domain + API), `Decision0003_An_approver_may_perform_owner_steps` |
| US-04 Only an approver closes | `T6_US04_An_owner_who_is_not_an_approver_cannot_close`, `US04_Owner_who_is_not_an_approver_cannot_close` |
| Full lifecycle by three roles | `Happy_path_Draft_to_Closed_by_three_roles_records_ClosedAt`, `US01_to_US04_Draft_to_Closed_by_three_roles_with_reject_and_full_history`, e2e demo |
| FR-20 Audit every change (who, when, from/to, comment) | `FR20_*`, `FR56_Attachment_add_and_remove_are_audited` |
| FR-21 History append-only | `FR21_Database_rejects_updates_and_deletes_of_history_rows`, `FR21_The_app_cannot_modify_history_through_EF`, `FR21_There_is_no_api_to_change_or_delete_history_or_cars` |
| FR-30/31 / US-05 Dashboard and list filters | `FR30_FR31_US05_Dashboard_counts_match_the_list_filters` |
| FR-40/41 Notification recipients per event | `FR40_FR41_FR42_Rules_table_matches_requirements`, `FR40_Each_event_notifies_the_right_people`, `US08_Opening_queues_one_email_each_...`, `One_email_per_person_even_if_they_hold_two_roles_on_the_CAR` |
| FR-42/43 Due-soon, overdue, digest | `FR42_FR43_Reminders_due_soon_overdue_digest_and_no_duplicates_on_rerun`, `FR43_Overdue_also_emails_the_approver_for_High_and_Critical`, `Reminder_dedup_keys_are_per_day_and_recipient` |
| FR-44 Minimal content in messages | `FR44_Messages_never_contain_description_root_cause_or_comments`, `Email_html_is_encoded` |
| FR-45 / US-08 Outbox, retry, dedup, outage never blocks | `US08_FR45_Email_outage_never_blocks_the_action_and_the_message_is_retried`, `FR45_Failed_sends_back_off_...`, `FR45_Same_event_produces_the_same_dedup_keys_...` |
| FR-46 Non-prod redirect, fail closed | `FR46_Outside_production_every_email_goes_to_the_test_mailbox`, `FR46_Missing_redirect_outside_production_fails_closed`, `FR46_Dispatched_email_goes_only_to_the_test_mailbox` |
| FR-50 Max 20 active attachments (decision 0004) | `FR50_At_most_20_active_attachments_removed_ones_do_not_count`, `FR50_Twenty_first_active_attachment_is_rejected` |
| FR-51 / US-07 Size and type limits | `US07_30MB_file_is_rejected_413_...`, `Boundary_exactly_25MB_is_accepted`, `US07_Executable_or_renamed_file_is_rejected_415_...`, `FileTypeInspectorTests.*`, `LocalFileAttachmentStoreTests.*`, `FR51_Extension_allow_list`, e2e demo |
| FR-52/53 Private storage, download via API with role check | `US07_Upload_5MB_photo_list_and_download_through_the_api`, `US07_User_without_a_CAR_role_cannot_download_by_url`, `Stored_names_that_are_not_guid_paths_are_refused`, `Users_not_involved_in_the_CAR_cannot_upload` |
| FR-55/56 Soft delete, read-only when final, audited | `US07_FR55_FR56_Remove_hides_the_attachment_...`, `FR55_*` |
| NFR-05 Seed import (idempotent, no notifications) | `NFR05_Seed_imported_20_snapshots_...`, `NFR05_Re_import_overwrites_nothing_and_reports_conflicts`, `Seed_import_never_notifies`, `Seed_import_writes_one_clearly_labelled_entry_...` |
| Security: every `/api/*` authenticated, 401/403 codes | `Every_api_endpoint_requires_authorization_and_none_allows_anonymous`, `Every_api_endpoint_returns_401_auth_required_to_anonymous_callers`, `Signed_in_user_without_a_CAR_role_gets_403_auth_no_role`, e2e no-access test |
| Security: CSRF, headers, no stack traces | `Unsafe_api_requests_without_the_anti_forgery_token_are_rejected`, `Security_headers_are_set`, `Errors_do_not_leak_stack_traces` |
| Security: sign-in, cookie flags, role changes apply at once | `AuthTests.*` |
| CAR numbering (decision 0008), idempotent create | `Car_numbers_continue_after_the_seed_and_are_unique_under_concurrency`, `Idempotency_key_returns_the_same_CAR_instead_of_a_duplicate` |

## Not covered by automated tests

- Teams delivery through the Agents SDK (not implemented, decision 0006) and ACS email against a live resource.
- Comments (FR-06) and audit-pack export (FR-23/FR-58), which were not built.
- Accessibility was checked by hand only (labels, focus on dialogs, skip link, keyboard flow); there is no axe scan.
