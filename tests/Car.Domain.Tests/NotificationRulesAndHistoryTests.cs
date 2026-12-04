using Car.Domain.Cars;
using Car.Domain.History;
using Car.Domain.Notifications;
using static Car.Domain.Tests.TestCars;

namespace Car.Domain.Tests;

/// <summary>FR-40 to FR-43 (who is notified) and FR-20 (what is audited).</summary>
public class NotificationRulesAndHistoryTests
{
    [Theory]
    [InlineData(NotificationEvent.CarOpened, new[] { RecipientRole.Owner, RecipientRole.Approver }, true)]
    [InlineData(NotificationEvent.SentToVerification, new[] { RecipientRole.Approver }, false)]
    [InlineData(NotificationEvent.Rejected, new[] { RecipientRole.Owner }, false)]
    [InlineData(NotificationEvent.Closed, new[] { RecipientRole.Initiator, RecipientRole.Owner }, true)]
    [InlineData(NotificationEvent.Cancelled, new[] { RecipientRole.Initiator, RecipientRole.Owner }, true)]
    [InlineData(NotificationEvent.OwnerReassigned, new[] { RecipientRole.Owner }, false)]
    [InlineData(NotificationEvent.DueSoon, new[] { RecipientRole.Owner }, false)]
    public void FR40_FR41_FR42_Rules_table_matches_requirements(NotificationEvent e, RecipientRole[] email, bool teams)
    {
        var rule = NotificationRules.For(e);
        Assert.Equal(email, rule.EmailTo);
        Assert.Equal(teams, rule.TeamsChannel);
    }

    [Theory]
    [InlineData(CarStatus.Draft, CarStatus.Open, NotificationEvent.CarOpened)]
    [InlineData(CarStatus.CorrectiveAction, CarStatus.Verification, NotificationEvent.SentToVerification)]
    [InlineData(CarStatus.Verification, CarStatus.CorrectiveAction, NotificationEvent.Rejected)]
    [InlineData(CarStatus.Verification, CarStatus.Closed, NotificationEvent.Closed)]
    [InlineData(CarStatus.Open, CarStatus.Cancelled, NotificationEvent.Cancelled)]
    public void Transitions_map_to_notification_events(CarStatus from, CarStatus to, NotificationEvent expected) =>
        Assert.Equal(expected, NotificationRules.ForTransition(from, to));

    [Theory]
    [InlineData(CarStatus.Open, CarStatus.Containment)]
    [InlineData(CarStatus.Containment, CarStatus.RootCauseAnalysis)]
    [InlineData(CarStatus.RootCauseAnalysis, CarStatus.CorrectiveAction)]
    public void Intermediate_steps_do_not_notify(CarStatus from, CarStatus to) =>
        Assert.Null(NotificationRules.ForTransition(from, to));

    [Theory]
    [InlineData(Severity.Low, 1)]
    [InlineData(Severity.Medium, 1)]
    [InlineData(Severity.High, 2)]
    [InlineData(Severity.Critical, 2)]
    public void FR43_Overdue_also_emails_the_approver_for_High_and_Critical(Severity severity, int count) =>
        Assert.Equal(count, NotificationRules.OverdueRecipients(severity).Count);

    [Fact]
    public void One_email_per_person_even_if_they_hold_two_roles_on_the_CAR()
    {
        var car = NewDraft(CompleteDraft() with { OwnerId = InitiatorId });
        var recipients = NotificationRules.ResolveRecipients(car, [RecipientRole.Initiator, RecipientRole.Owner]);
        Assert.Equal([InitiatorId], recipients);
    }

    [Fact]
    public void Seed_import_never_notifies()
    {
        var ev = new CarSeedImported(Guid.NewGuid(), Now, CarStatus.Open, "{}", null);
        Assert.Null(NotificationRules.ForDomainEvent(ev));
    }

    [Fact]
    public void Reminder_dedup_keys_are_per_day_and_recipient()
    {
        var car = Guid.NewGuid();
        var user = Guid.NewGuid();
        Assert.Equal(NotificationRules.OverdueDedupKey(car, Today, user), NotificationRules.OverdueDedupKey(car, Today, user));
        Assert.NotEqual(NotificationRules.OverdueDedupKey(car, Today, user), NotificationRules.OverdueDedupKey(car, Today.AddDays(1), user));
        Assert.NotEqual(NotificationRules.OverdueDedupKey(car, Today, user), NotificationRules.OverdueDedupKey(car, Today, Guid.NewGuid()));
    }

    // ---------------------------------------------------------------- history (FR-20)

    [Fact]
    public void FR20_Transition_is_audited_with_from_to_user_time_and_comment()
    {
        var car = InStatus(CarStatus.Verification);
        car.Transition(CarStatus.CorrectiveAction, "Needs more evidence", Approver, Now, Today);

        var entry = Assert.Single(CarHistoryEntry.FromEvent(Assert.Single(car.DomainEvents)));
        Assert.Equal(HistoryActions.StatusChanged, entry.Action);
        Assert.Equal(CarStatus.Verification, entry.FromStatus);
        Assert.Equal(CarStatus.CorrectiveAction, entry.ToStatus);
        Assert.Equal(ApproverId, entry.UserId);
        Assert.Equal(Now, entry.Timestamp);
        Assert.Equal("Needs more evidence", entry.Comment);
    }

    [Fact]
    public void FR20_Create_is_audited_with_initial_values()
    {
        var car = CorrectiveActionRequest.Create(Guid.NewGuid(), "CAR-2026-0100", CompleteDraft(), Initiator, Now).Value;
        var entries = car.DomainEvents.SelectMany(CarHistoryEntry.FromEvent).ToList();
        Assert.Contains(entries, e => e.Action == HistoryActions.Created);
        Assert.Contains(entries, e => e is { Action: HistoryActions.FieldChanged, Field: "title", OldValue: null });
    }

    [Fact]
    public void FR56_Attachment_add_and_remove_are_audited()
    {
        var car = InStatus(CarStatus.Open);
        var a = Attachments.Attachment.Create(Guid.NewGuid(), car.Id, "wi.pdf", "application/pdf", 10, new string('a', 64), $"{car.Id:N}/{Guid.NewGuid():N}", OwnerId, Now);
        car.AddAttachment(a, Owner, Now);
        car.RemoveAttachment(a.Id, Owner, Now);
        var actions = car.DomainEvents.SelectMany(CarHistoryEntry.FromEvent).Select(e => e.Action).ToList();
        Assert.Equal([HistoryActions.AttachmentAdded, HistoryActions.AttachmentRemoved], actions);
    }

    [Fact]
    public void Seed_import_writes_one_clearly_labelled_entry_and_no_invented_transitions()
    {
        var car = CorrectiveActionRequest.ImportSnapshot(new SeedSnapshot(
            "CAR-2026-0001", "Torque check", "Synthetic", CarSource.InternalAudit, Severity.High, "Acme Rockets - Plant 1",
            null, null, InitiatorId, OwnerId, ApproverId, Today, null, null, null, null, CarStatus.Closed, Now, Now, null), Now);

        var entry = Assert.Single(car.DomainEvents.SelectMany(CarHistoryEntry.FromEvent));
        Assert.Equal(HistoryActions.SeedImport, entry.Action);
        Assert.Null(entry.FromStatus);
        Assert.Equal(CarStatus.Closed, entry.ToStatus);
        Assert.Contains("Seed import", entry.Comment);
    }
}
