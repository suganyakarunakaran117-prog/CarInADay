namespace Car.Infrastructure.Persistence;

/// <summary>Remembers the CAR created for a (user, Idempotency-Key) pair so a retried POST doesn't create a duplicate.</summary>
public sealed class IdempotencyRecord
{
    public Guid UserId { get; set; }
    public string Key { get; set; } = string.Empty;
    public Guid CarId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
