using Car.Application.Abstractions;
using Car.Application.Notifications;
using Car.Domain.Attachments;
using Car.Domain.Cars;
using Car.Domain.Common;
using Car.Domain.History;
using Car.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace Car.Infrastructure.Persistence;

/// <summary>
/// Turns domain events into audit history rows and notification outbox rows inside the SAME SaveChanges call,
/// so the CAR change, its history and its notifications commit or roll back together.
/// Also guards the audit trail: history rows can never be modified or deleted through EF, and CARs and
/// attachments are never physically deleted.
/// </summary>
public sealed class DomainEventsInterceptor(IOptions<NotificationOptions> options, TimeProvider time) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is CarDbContext db) ProcessAsync(db, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is CarDbContext db) await ProcessAsync(db, cancellationToken);
        return result;
    }

    private async Task ProcessAsync(CarDbContext db, CancellationToken ct)
    {
        GuardAuditTrail(db);

        var raised = db.ChangeTracker.Entries<CorrectiveActionRequest>()
            .Select(e => e.Entity)
            .Where(c => c.DomainEvents.Count > 0)
            .SelectMany(c => c.DequeueEvents().Select(ev => (Car: c, Event: ev)))
            .ToList();
        if (raised.Count == 0) return;

        var notifications = new List<(CorrectiveActionRequest Car, NotificationEvent Kind, DomainEvent Event)>();
        foreach (var (car, ev) in raised)
        {
            db.CarHistory.AddRange(CarHistoryEntry.FromEvent(ev));
            if (NotificationRules.ForDomainEvent(ev) is { } kind) notifications.Add((car, kind, ev));
        }
        if (notifications.Count == 0) return;

        var userIds = notifications
            .SelectMany(n => new[] { (Guid?)n.Car.InitiatorId, n.Car.OwnerId, n.Car.ApproverId })
            .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();

        // Recipient addresses come from the server-managed user record, never from the request.
        var users = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.Email })
            .ToDictionaryAsync(u => u.Id, u => new UserInfo(u.Id, u.DisplayName, u.Email ?? string.Empty, CarRole.None), ct);

        var now = time.GetUtcNow();
        foreach (var (car, kind, ev) in notifications)
        {
            db.OutboxMessages.AddRange(NotificationComposer.ForEvent(kind, ev.EventId, car, users, options.Value, now));
        }
    }

    private static void GuardAuditTrail(CarDbContext db)
    {
        foreach (var entry in db.ChangeTracker.Entries())
        {
            switch (entry.Entity)
            {
                case CarHistoryEntry when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw new InvalidOperationException("CAR history is append-only and cannot be changed or deleted.");
                case CorrectiveActionRequest when entry.State == EntityState.Deleted:
                    throw new InvalidOperationException("CARs are never physically deleted; cancel them instead.");
                case Attachment when entry.State == EntityState.Deleted:
                    throw new InvalidOperationException("Attachments are soft-deleted only.");
            }
        }
    }
}
