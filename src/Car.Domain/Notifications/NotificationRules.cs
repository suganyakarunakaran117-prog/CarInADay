using Car.Domain.Cars;
using Car.Domain.Common;

namespace Car.Domain.Notifications;

public enum NotificationEvent
{
    CarOpened,
    SentToVerification,
    Rejected,
    Closed,
    Cancelled,
    OwnerReassigned,
    DueSoon,
    Overdue,
    OverdueDigest,
}

public enum RecipientRole
{
    Initiator,
    Owner,
    Approver,
}

public enum NotificationChannel
{
    Email,
    Teams,
}

public sealed record NotificationRule(NotificationEvent Event, IReadOnlyList<RecipientRole> EmailTo, bool TeamsChannel);

/// <summary>
/// Table-driven notification rules (FR-40 to FR-43, build plan section 5). Single source of truth for
/// which event notifies whom.
/// </summary>
public static class NotificationRules
{
    public const int DueSoonDays = 3;

    public static IReadOnlyList<NotificationRule> Table { get; } =
    [
        new(NotificationEvent.CarOpened, [RecipientRole.Owner, RecipientRole.Approver], TeamsChannel: true),
        new(NotificationEvent.SentToVerification, [RecipientRole.Approver], TeamsChannel: false),
        new(NotificationEvent.Rejected, [RecipientRole.Owner], TeamsChannel: false),
        new(NotificationEvent.Closed, [RecipientRole.Initiator, RecipientRole.Owner], TeamsChannel: true),
        new(NotificationEvent.Cancelled, [RecipientRole.Initiator, RecipientRole.Owner], TeamsChannel: true),
        // "New owner": the CAR's owner after reassignment.
        new(NotificationEvent.OwnerReassigned, [RecipientRole.Owner], TeamsChannel: false),
        new(NotificationEvent.DueSoon, [RecipientRole.Owner], TeamsChannel: false),
        // Overdue approver recipients depend on severity: see OverdueRecipients.
        new(NotificationEvent.Overdue, [RecipientRole.Owner], TeamsChannel: false),
    ];

    public static NotificationRule For(NotificationEvent e) => Table.Single(r => r.Event == e);

    /// <summary>Maps a workflow transition to the notification event it triggers, if any.</summary>
    public static NotificationEvent? ForTransition(CarStatus from, CarStatus to) => (from, to) switch
    {
        (CarStatus.Draft, CarStatus.Open) => NotificationEvent.CarOpened,
        (CarStatus.CorrectiveAction, CarStatus.Verification) => NotificationEvent.SentToVerification,
        (CarStatus.Verification, CarStatus.CorrectiveAction) => NotificationEvent.Rejected,
        (_, CarStatus.Closed) => NotificationEvent.Closed,
        (_, CarStatus.Cancelled) => NotificationEvent.Cancelled,
        _ => null,
    };

    /// <summary>Maps a domain event to its notification event, if any. Seed import never notifies.</summary>
    public static NotificationEvent? ForDomainEvent(DomainEvent domainEvent) => domainEvent switch
    {
        CarStatusChanged e => ForTransition(e.From, e.To),
        CarOwnerReassigned => NotificationEvent.OwnerReassigned,
        _ => null,
    };

    /// <summary>FR-43: overdue emails go to the owner; High/Critical also to the approver.</summary>
    public static IReadOnlyList<RecipientRole> OverdueRecipients(Severity? severity) =>
        severity is Severity.High or Severity.Critical
            ? [RecipientRole.Owner, RecipientRole.Approver]
            : [RecipientRole.Owner];

    /// <summary>Resolves recipient roles to distinct user ids (a person holding two roles gets one email).</summary>
    public static IReadOnlyList<Guid> ResolveRecipients(CorrectiveActionRequest car, IEnumerable<RecipientRole> roles) =>
        roles.Select(r => r switch
            {
                RecipientRole.Initiator => (Guid?)car.InitiatorId,
                RecipientRole.Owner => car.OwnerId,
                RecipientRole.Approver => car.ApproverId,
                _ => null,
            })
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

    // Dedup keys: one logical notification per event occurrence and recipient (FR-45).
    public static string EventDedupKey(NotificationEvent e, Guid carId, Guid eventId, string recipient) =>
        $"{e}:{carId:N}:{eventId:N}:{recipient}".ToLowerInvariant();

    public static string DueSoonDedupKey(Guid carId, DateOnly dueDate, Guid recipientUserId) =>
        $"duesoon:{carId:N}:{dueDate:yyyyMMdd}:{recipientUserId:N}";

    public static string OverdueDedupKey(Guid carId, DateOnly day, Guid recipientUserId) =>
        $"overdue:{carId:N}:{day:yyyyMMdd}:{recipientUserId:N}";

    public static string OverdueDigestDedupKey(DateOnly day) => $"overdue-digest:{day:yyyyMMdd}";
}
