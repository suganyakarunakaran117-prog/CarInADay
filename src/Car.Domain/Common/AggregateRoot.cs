namespace Car.Domain.Common;

/// <summary>Base for domain events. EventId makes each occurrence unique (used in notification dedup keys).</summary>
public abstract record DomainEvent(Guid CarId, Guid? ActorId, DateTimeOffset OccurredAt)
{
    public Guid EventId { get; init; } = Guid.NewGuid();
}

public abstract class AggregateRoot
{
    private readonly List<DomainEvent> _events = [];

    public IReadOnlyList<DomainEvent> DomainEvents => _events;

    protected void Raise(DomainEvent domainEvent) => _events.Add(domainEvent);

    public IReadOnlyList<DomainEvent> DequeueEvents()
    {
        var copy = _events.ToArray();
        _events.Clear();
        return copy;
    }
}
