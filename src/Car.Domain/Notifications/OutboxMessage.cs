namespace Car.Domain.Notifications;

public enum OutboxStatus
{
    Pending,
    Sent,
    Failed,
}

/// <summary>Transactional outbox row: written in the same transaction as the business change.</summary>
public sealed class OutboxMessage
{
    private OutboxMessage() { } // EF

    public Guid Id { get; private set; }
    public Guid? CarId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public NotificationChannel Channel { get; private set; }

    /// <summary>Email address (resolved from the server-managed user record) or Teams channel key.</summary>
    public string Recipient { get; private set; } = string.Empty;

    public Guid? RecipientUserId { get; private set; }

    /// <summary>Only number, title, severity, status, due date, what changed and a link (FR-44).</summary>
    public string PayloadJson { get; private set; } = string.Empty;

    /// <summary>Unique: one logical notification per event occurrence and recipient (FR-45).</summary>
    public string DedupKey { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public string? LastError { get; private set; }
    public OutboxStatus Status { get; private set; }

    public static OutboxMessage Create(
        Guid? carId, NotificationEvent eventType, NotificationChannel channel, string recipient, Guid? recipientUserId,
        string payloadJson, string dedupKey, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        CarId = carId,
        EventType = eventType.ToString(),
        Channel = channel,
        Recipient = recipient,
        RecipientUserId = recipientUserId,
        PayloadJson = payloadJson,
        DedupKey = dedupKey,
        CreatedAt = now,
        NextAttemptAt = now,
        Status = OutboxStatus.Pending,
    };

    public void MarkSent(DateTimeOffset now)
    {
        Attempts++;
        SentAt = now;
        LastError = null;
        Status = OutboxStatus.Sent;
    }

    /// <summary>Records a failed attempt with exponential back-off; gives up after <paramref name="maxAttempts"/>.</summary>
    public void MarkFailed(string error, DateTimeOffset now, int maxAttempts, TimeSpan baseDelay)
    {
        Attempts++;
        LastError = error.Length > 1000 ? error[..1000] : error;
        if (Attempts >= maxAttempts)
        {
            Status = OutboxStatus.Failed;
            return;
        }
        var delay = TimeSpan.FromTicks(baseDelay.Ticks * (long)Math.Pow(2, Attempts - 1));
        var cap = TimeSpan.FromHours(1);
        NextAttemptAt = now + (delay > cap ? cap : delay);
    }
}
