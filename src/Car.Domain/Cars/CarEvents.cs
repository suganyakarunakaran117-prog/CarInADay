using Car.Domain.Common;

namespace Car.Domain.Cars;

public sealed record FieldChange(string Field, string? OldValue, string? NewValue);

public sealed record CarCreated(Guid CarId, Guid UserId, DateTimeOffset OccurredAt, string Number)
    : DomainEvent(CarId, UserId, OccurredAt);

public sealed record CarFieldsChanged(Guid CarId, Guid UserId, DateTimeOffset OccurredAt, IReadOnlyList<FieldChange> Changes)
    : DomainEvent(CarId, UserId, OccurredAt);

public sealed record CarStatusChanged(
    Guid CarId, Guid UserId, DateTimeOffset OccurredAt,
    string TransitionId, CarStatus From, CarStatus To, string? Comment)
    : DomainEvent(CarId, UserId, OccurredAt);

public sealed record CarOwnerReassigned(Guid CarId, Guid UserId, DateTimeOffset OccurredAt, Guid? OldOwnerId, Guid NewOwnerId)
    : DomainEvent(CarId, UserId, OccurredAt);

public sealed record AttachmentAdded(Guid CarId, Guid UserId, DateTimeOffset OccurredAt, Guid AttachmentId, string FileName, long SizeBytes)
    : DomainEvent(CarId, UserId, OccurredAt);

public sealed record AttachmentRemoved(Guid CarId, Guid UserId, DateTimeOffset OccurredAt, Guid AttachmentId, string FileName)
    : DomainEvent(CarId, UserId, OccurredAt);

/// <summary>Raised by the dev-only seed importer. Carries the snapshot of initial fields; no history is invented.</summary>
public sealed record CarSeedImported(Guid CarId, DateTimeOffset OccurredAt, CarStatus Status, string SnapshotJson, string? Comment)
    : DomainEvent(CarId, null, OccurredAt);
