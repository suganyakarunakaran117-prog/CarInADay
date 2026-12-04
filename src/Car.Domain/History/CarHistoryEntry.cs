using Car.Domain.Cars;
using Car.Domain.Common;

namespace Car.Domain.History;

public static class HistoryActions
{
    public const string Created = "Created";
    public const string FieldChanged = "FieldChanged";
    public const string StatusChanged = "StatusChanged";
    public const string OwnerReassigned = "OwnerReassigned";
    public const string AttachmentAdded = "AttachmentAdded";
    public const string AttachmentRemoved = "AttachmentRemoved";
    public const string SeedImport = "SeedImport";
}

/// <summary>Append-only audit record. No setters are exposed; the app never updates or deletes rows.</summary>
public sealed class CarHistoryEntry
{
    private CarHistoryEntry() { } // EF

    public long Id { get; private set; }
    public Guid CarId { get; private set; }
    public Guid EventId { get; private set; }
    public DateTimeOffset Timestamp { get; private set; }

    /// <summary>Null only for the dev seed import (system action, no signed-in user).</summary>
    public Guid? UserId { get; private set; }

    public string Action { get; private set; } = string.Empty;
    public CarStatus? FromStatus { get; private set; }
    public CarStatus? ToStatus { get; private set; }
    public string? Field { get; private set; }
    public string? OldValue { get; private set; }
    public string? NewValue { get; private set; }
    public string? Comment { get; private set; }

    private static CarHistoryEntry From(DomainEvent e, string action) => new()
    {
        CarId = e.CarId,
        EventId = e.EventId,
        Timestamp = e.OccurredAt,
        UserId = e.ActorId,
        Action = action,
    };

    /// <summary>Maps a domain event to the history rows it produces (written in the same transaction).</summary>
    public static IReadOnlyList<CarHistoryEntry> FromEvent(DomainEvent domainEvent) => domainEvent switch
    {
        CarCreated e => [With(From(e, HistoryActions.Created), to: CarStatus.Draft, newValue: e.Number, comment: "CAR raised as Draft")],
        CarFieldsChanged e => e.Changes
            .Select(c => With(From(e, HistoryActions.FieldChanged), field: c.Field, oldValue: c.OldValue, newValue: c.NewValue))
            .ToList(),
        CarStatusChanged e => [With(From(e, HistoryActions.StatusChanged), from: e.From, to: e.To, comment: e.Comment, field: e.TransitionId)],
        CarOwnerReassigned e => [With(From(e, HistoryActions.OwnerReassigned), field: CarFields.OwnerId,
            oldValue: e.OldOwnerId?.ToString(), newValue: e.NewOwnerId.ToString())],
        AttachmentAdded e => [With(From(e, HistoryActions.AttachmentAdded), field: "attachment",
            newValue: e.FileName, comment: $"Attachment {e.AttachmentId} ({e.SizeBytes} bytes)")],
        AttachmentRemoved e => [With(From(e, HistoryActions.AttachmentRemoved), field: "attachment",
            oldValue: e.FileName, comment: $"Attachment {e.AttachmentId} removed (file kept for audit)")],
        CarSeedImported e => [With(From(e, HistoryActions.SeedImport), to: e.Status, newValue: e.SnapshotJson,
            comment: "Seed import from car-seed.csv: initial field values of a synthetic snapshot. No earlier history exists."
                     + (e.Comment is null ? string.Empty : $" Cancellation comment: {e.Comment}"))],
        _ => [],
    };

    private static CarHistoryEntry With(
        CarHistoryEntry entry, CarStatus? from = null, CarStatus? to = null, string? field = null,
        string? oldValue = null, string? newValue = null, string? comment = null)
    {
        entry.FromStatus = from;
        entry.ToStatus = to;
        entry.Field = field;
        entry.OldValue = oldValue;
        entry.NewValue = newValue;
        entry.Comment = comment;
        return entry;
    }
}
