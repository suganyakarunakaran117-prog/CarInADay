using Car.Application.Abstractions;
using Car.Application.Notifications;
using Car.Domain.Cars;
using Car.Domain.Notifications;
using Microsoft.Extensions.Options;

namespace Car.Application.Reminders;

public sealed record ReminderRunResult(DateOnly PlantDate, int DueSoonCars, int OverdueCars, int MessagesQueued);

/// <summary>
/// Daily reminders (FR-42, FR-43). Idempotent per plant day: dedup keys include the date, so running twice
/// on the same day queues nothing new. Draft CARs are excluded (decision 0005).
/// </summary>
public sealed class ReminderService(
    ICarRepository cars,
    IUserDirectory users,
    INotificationOutbox outbox,
    IPlantClock clock,
    IOptions<NotificationOptions> options)
{
    public async Task<ReminderRunResult> RunAsync(DateOnly plantToday, CancellationToken ct)
    {
        var opts = options.Value;
        var dueSoonDate = plantToday.AddDays(NotificationRules.DueSoonDays);
        var candidates = await cars.GetRemindableAsync(dueSoonDate, ct);

        var dueSoon = candidates.Where(c => c.DueDate == dueSoonDate).ToList();
        var overdue = candidates.Where(c => c.IsOverdue(plantToday)).OrderBy(c => c.DueDate).ThenBy(c => c.Number).ToList();

        var userIds = candidates.SelectMany(c => new[] { c.OwnerId, c.ApproverId })
            .Where(id => id.HasValue).Select(id => id!.Value);
        var map = await users.GetManyAsync(userIds, ct);

        var now = clock.UtcNow;
        var messages = new List<OutboxMessage>();

        foreach (var car in dueSoon)
        {
            var payload = NotificationComposer.Serialize(NotificationComposer.ForCar(NotificationEvent.DueSoon, car, opts));
            foreach (var uid in NotificationRules.ResolveRecipients(car, NotificationRules.For(NotificationEvent.DueSoon).EmailTo))
            {
                if (!map.TryGetValue(uid, out var u)) continue;
                messages.Add(OutboxMessage.Create(car.Id, NotificationEvent.DueSoon, NotificationChannel.Email, u.Email, uid,
                    payload, NotificationRules.DueSoonDedupKey(car.Id, car.DueDate!.Value, uid), now));
            }
        }

        foreach (var car in overdue)
        {
            var payload = NotificationComposer.Serialize(NotificationComposer.ForCar(NotificationEvent.Overdue, car, opts));
            foreach (var uid in NotificationRules.ResolveRecipients(car, NotificationRules.OverdueRecipients(car.Severity)))
            {
                if (!map.TryGetValue(uid, out var u)) continue;
                messages.Add(OutboxMessage.Create(car.Id, NotificationEvent.Overdue, NotificationChannel.Email, u.Email, uid,
                    payload, NotificationRules.OverdueDedupKey(car.Id, plantToday, uid), now));
            }
        }

        if (overdue.Count > 0)
        {
            var items = overdue.Select(c => new DigestItem(c.Number, c.Title, c.Severity?.ToString() ?? "-",
                NotificationComposer.Format(c.DueDate), NotificationComposer.CarLink(opts, c.Id))).ToList();
            var digest = new NotificationPayload(NotificationEvent.OverdueDigest.ToString(), "Overdue digest",
                $"{overdue.Count} overdue CAR(s) on {plantToday:yyyy-MM-dd}", "-", "Overdue",
                plantToday.ToString("yyyy-MM-dd"), $"{overdue.Count} CAR(s) are past their due date.",
                $"{opts.AppBaseUrl.TrimEnd('/')}/cars?overdue=true", items);
            messages.Add(OutboxMessage.Create(null, NotificationEvent.OverdueDigest, NotificationChannel.Teams, opts.TeamsChannelKey,
                null, NotificationComposer.Serialize(digest), NotificationRules.OverdueDigestDedupKey(plantToday), now));
        }

        var queued = await outbox.EnqueueIfNewAsync(messages, ct);
        return new ReminderRunResult(plantToday, dueSoon.Count, overdue.Count, queued);
    }
}
