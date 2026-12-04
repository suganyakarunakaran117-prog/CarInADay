using Car.Domain.Cars;

namespace Car.Application.Cars;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record UserRef(Guid Id, string DisplayName, string Email);

public sealed record CarListQuery
{
    public const int MaxPageSize = 100;

    public CarStatus? Status { get; init; }
    public Severity? Severity { get; init; }
    public string? Plant { get; init; }
    public Guid? OwnerId { get; init; }
    public bool? Overdue { get; init; }

    /// <summary>Matches CAR number, title or part number (FR-32).</summary>
    public string? Search { get; init; }

    /// <summary>dueDate | -dueDate | createdAt | -createdAt (default -createdAt).</summary>
    public string? Sort { get; init; }

    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

public sealed record CarListItemDto(
    Guid Id, string Number, string Title, CarStatus Status, Severity? Severity, CarSource? Source,
    string Plant, string? Line, string? PartNumber, Guid? OwnerId, string? OwnerName, DateOnly? DueDate,
    bool IsOverdue, DateTimeOffset CreatedAt);

public sealed record CreateCarRequest(
    string? Title, string? Description, CarSource? Source, Severity? Severity, string? Plant,
    string? Line, string? PartNumber, Guid? OwnerId, Guid? ApproverId, DateOnly? DueDate);

/// <summary>Partial update: omitted (null) fields are unchanged. RowVersion is required (optimistic concurrency).</summary>
public sealed record UpdateCarRequest(
    string? RowVersion,
    string? Title = null, string? Description = null, CarSource? Source = null, Severity? Severity = null,
    string? Plant = null, string? Line = null, string? PartNumber = null, Guid? OwnerId = null, Guid? ApproverId = null,
    DateOnly? DueDate = null, string? ContainmentAction = null, string? RootCause = null,
    string? CorrectiveActionPlan = null, string? VerificationNotes = null);

public sealed record TransitionRequest(CarStatus ToStatus, string? Comment, string? RowVersion);

public sealed record ReassignOwnerRequest(Guid NewOwnerId, string? RowVersion);

public sealed record TransitionOptionDto(string Id, CarStatus ToStatus, string Label, bool RequiresComment, IReadOnlyList<string> MissingFields);

public sealed record CarPermissionsDto(
    IReadOnlyList<string> EditableFields,
    IReadOnlyList<TransitionOptionDto> Transitions,
    bool CanReassignOwner,
    bool CanAddAttachment);

public sealed record AttachmentDto(
    Guid Id, Guid CarId, string FileName, string ContentType, long SizeBytes, UserRef? UploadedBy,
    DateTimeOffset UploadedAt, bool CanRemove);

public sealed record CarDetailDto(
    Guid Id, string Number, string Title, string Description, CarSource? Source, Severity? Severity,
    string Plant, string? Line, string? PartNumber, CarStatus Status,
    UserRef? Initiator, UserRef? Owner, UserRef? Approver, DateOnly? DueDate, bool IsOverdue,
    string? ContainmentAction, string? RootCause, string? CorrectiveActionPlan, string? VerificationNotes,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? ClosedAt,
    string RowVersion, IReadOnlyList<AttachmentDto> Attachments, CarPermissionsDto Permissions);

public sealed record HistoryEntryDto(
    long Id, DateTimeOffset Timestamp, UserRef? User, string Action, CarStatus? FromStatus, CarStatus? ToStatus,
    string? Field, string? OldValue, string? NewValue, string? Comment);

public sealed record UserOptionDto(Guid Id, string DisplayName, string Email, IReadOnlyList<string> Roles);

public sealed record CurrentUserDto(Guid Id, string DisplayName, string Email, IReadOnlyList<string> Roles, IReadOnlyList<string> EffectiveRoles);
