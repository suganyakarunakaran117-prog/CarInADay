using System.Globalization;
using Car.Domain.Attachments;
using Car.Domain.Common;

namespace Car.Domain.Cars;

/// <summary>The CAR aggregate. Status only changes through <see cref="Transition"/>, guarded by <see cref="CarWorkflow"/>.</summary>
public sealed class CorrectiveActionRequest : AggregateRoot
{
    private readonly List<Attachment> _attachments = [];

    private CorrectiveActionRequest() { } // EF

    public Guid Id { get; private set; }
    public string Number { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public CarSource? Source { get; private set; }
    public Severity? Severity { get; private set; }
    public string Plant { get; private set; } = string.Empty;
    public string? Line { get; private set; }
    public string? PartNumber { get; private set; }
    public Guid InitiatorId { get; private set; }
    public Guid? OwnerId { get; private set; }
    public Guid? ApproverId { get; private set; }

    /// <summary>Plant-local calendar date.</summary>
    public DateOnly? DueDate { get; private set; }

    public CarStatus Status { get; private set; }
    public string? ContainmentAction { get; private set; }
    public string? RootCause { get; private set; }
    public string? CorrectiveActionPlan { get; private set; }
    public string? VerificationNotes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>Optimistic concurrency token (SQL Server rowversion).</summary>
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<Attachment> Attachments => _attachments;

    public int ActiveAttachmentCount => _attachments.Count(a => !a.IsDeleted);

    /// <summary>FR-31: overdue when the due date has passed and the CAR isn't Closed or Cancelled.</summary>
    public bool IsOverdue(DateOnly plantToday) => DueDate is { } due && due < plantToday && !Status.IsFinal();

    // ---------------------------------------------------------------- create

    public static Result<CorrectiveActionRequest> Create(Guid id, string number, CarFieldUpdate data, Actor actor, DateTimeOffset now)
    {
        if (!actor.Has(CarRole.Initiator))
        {
            return Error.Forbidden("Only users with Car.Initiator can raise a CAR.");
        }

        var errors = new Dictionary<string, string[]>();
        Require(errors, CarFields.Title, data.Title, "Title");
        Require(errors, CarFields.Description, data.Description, "Description");
        Require(errors, CarFields.Plant, data.Plant, "Plant");
        if (data.Source is null) errors[CarFields.Source] = ["Source is required"];
        if (data.Severity is null) errors[CarFields.Severity] = ["Severity is required"];
        ValidateLengths(errors, data);
        if (errors.Count > 0) return Error.Validation(errors);

        var car = new CorrectiveActionRequest
        {
            Id = id,
            Number = number,
            Title = data.Title!.Trim(),
            Description = data.Description!.Trim(),
            Source = data.Source,
            Severity = data.Severity,
            Plant = data.Plant!.Trim(),
            Line = Clean(data.Line),
            PartNumber = Clean(data.PartNumber),
            OwnerId = data.OwnerId,
            ApproverId = data.ApproverId,
            DueDate = data.DueDate,
            InitiatorId = actor.UserId,
            Status = CarStatus.Draft,
            CreatedAt = now,
            UpdatedAt = now,
        };

        car.Raise(new CarCreated(id, actor.UserId, now, number) { });
        var initial = car.Snapshot().Where(kv => kv.Value is not null)
            .Select(kv => new FieldChange(kv.Key, null, kv.Value)).ToList();
        car.Raise(new CarFieldsChanged(id, actor.UserId, now, initial));
        return car;
    }

    // ---------------------------------------------------------------- edit

    public Result UpdateFields(CarFieldUpdate update, Actor actor, DateTimeOffset now)
    {
        if (Status.IsFinal()) return ReadOnlyError();

        var editableNow = CarFieldPolicy.EditableInStatus(Status);
        var editableByActor = CarFieldPolicy.EditableBy(this, actor);
        var supplied = Supplied(update).ToList();
        if (supplied.Count == 0) return Result.Success();

        foreach (var field in supplied)
        {
            if (!editableNow.Contains(field))
            {
                return new Error(ErrorCodes.FieldLocked,
                    $"'{field}' cannot be changed while the CAR is {Status}.", ErrorKind.Unprocessable);
            }
            if (!editableByActor.Contains(field))
            {
                return Error.Forbidden("You are not allowed to edit this CAR in its current status.");
            }
        }

        var errors = new Dictionary<string, string[]>();
        ValidateLengths(errors, update);
        // Required draft fields can't be blanked once set.
        if (update.Title is not null && string.IsNullOrWhiteSpace(update.Title)) errors[CarFields.Title] = ["Title is required"];
        if (update.Description is not null && string.IsNullOrWhiteSpace(update.Description)) errors[CarFields.Description] = ["Description is required"];
        if (update.Plant is not null && string.IsNullOrWhiteSpace(update.Plant)) errors[CarFields.Plant] = ["Plant is required"];
        if (errors.Count > 0) return Error.Validation(errors, "One or more fields are invalid");

        var before = Snapshot();
        if (update.Title is not null) Title = update.Title.Trim();
        if (update.Description is not null) Description = update.Description.Trim();
        if (update.Source is not null) Source = update.Source;
        if (update.Severity is not null) Severity = update.Severity;
        if (update.Plant is not null) Plant = update.Plant.Trim();
        if (update.Line is not null) Line = Clean(update.Line);
        if (update.PartNumber is not null) PartNumber = Clean(update.PartNumber);
        if (update.OwnerId is not null) OwnerId = update.OwnerId;
        if (update.ApproverId is not null) ApproverId = update.ApproverId;
        if (update.DueDate is not null) DueDate = update.DueDate;
        if (update.ContainmentAction is not null) ContainmentAction = Clean(update.ContainmentAction);
        if (update.RootCause is not null) RootCause = Clean(update.RootCause);
        if (update.CorrectiveActionPlan is not null) CorrectiveActionPlan = Clean(update.CorrectiveActionPlan);
        if (update.VerificationNotes is not null) VerificationNotes = Clean(update.VerificationNotes);

        var after = Snapshot();
        var changes = after.Where(kv => before[kv.Key] != kv.Value)
            .Select(kv => new FieldChange(kv.Key, before[kv.Key], kv.Value)).ToList();
        if (changes.Count > 0)
        {
            UpdatedAt = now;
            Raise(new CarFieldsChanged(Id, actor.UserId, now, changes));
        }
        return Result.Success();
    }

    // ---------------------------------------------------------------- workflow

    public Result<TransitionRule> Transition(CarStatus to, string? comment, Actor actor, DateTimeOffset now, DateOnly plantToday)
    {
        if (comment is { Length: > CarFields.CommentMax })
        {
            return Error.Validation("comment", $"Comment must be {CarFields.CommentMax} characters or fewer.");
        }

        var evaluation = CarWorkflow.Evaluate(this, to, actor, comment, plantToday);
        if (evaluation.IsFailure) return evaluation;

        var from = Status;
        Status = to;
        UpdatedAt = now;
        if (to == CarStatus.Closed) ClosedAt = now;

        Raise(new CarStatusChanged(Id, actor.UserId, now, evaluation.Value.Id, from, to, Clean(comment)));
        return evaluation;
    }

    public Result ReassignOwner(Guid newOwnerId, Actor actor, DateTimeOffset now)
    {
        if (Status.IsFinal()) return ReadOnlyError();
        if (!actor.Has(CarRole.Approver)) return Error.Forbidden("Only an approver can reassign the owner.");
        if (Status == CarStatus.Draft)
        {
            return new Error(ErrorCodes.FieldLocked,
                "A Draft CAR's owner is set by its initiator; reassignment applies once the CAR is open.", ErrorKind.Unprocessable);
        }
        if (OwnerId == newOwnerId) return Result.Success();

        var old = OwnerId;
        OwnerId = newOwnerId;
        UpdatedAt = now;
        Raise(new CarOwnerReassigned(Id, actor.UserId, now, old, newOwnerId));
        return Result.Success();
    }

    // ---------------------------------------------------------------- attachments

    /// <summary>The initiator, the assigned owner and any Approver can add, while the CAR isn't final.</summary>
    public Result CanAddAttachment(Actor actor)
    {
        if (Status.IsFinal()) return ReadOnlyError();
        var allowed = actor.Has(CarRole.Approver)
                      || (actor.HasAnyCarRole && (InitiatorId == actor.UserId || OwnerId == actor.UserId));
        if (!allowed) return Error.Forbidden("Only the initiator, the assigned owner or an approver can add attachments.");
        if (ActiveAttachmentCount >= AttachmentRules.MaxActivePerCar)
        {
            return new Error(ErrorCodes.FileLimitReached,
                $"A CAR can have at most {AttachmentRules.MaxActivePerCar} attachments.", ErrorKind.Unprocessable);
        }
        return Result.Success();
    }

    public Result AddAttachment(Attachment attachment, Actor actor, DateTimeOffset now)
    {
        var check = CanAddAttachment(actor);
        if (check.IsFailure) return check;
        if (attachment.CarId != Id) throw new InvalidOperationException("Attachment belongs to another CAR.");

        _attachments.Add(attachment);
        UpdatedAt = now;
        Raise(new AttachmentAdded(Id, actor.UserId, now, attachment.Id, attachment.FileName, attachment.SizeBytes));
        return Result.Success();
    }

    public bool CanRemoveAttachment(Attachment attachment, Actor actor) =>
        !Status.IsFinal() && !attachment.IsDeleted
        && (actor.Has(CarRole.Approver) || (actor.HasAnyCarRole && attachment.UploadedBy == actor.UserId));

    /// <summary>Soft delete: hidden from the CAR, file kept for audit (FR-55).</summary>
    public Result RemoveAttachment(Guid attachmentId, Actor actor, DateTimeOffset now)
    {
        var attachment = _attachments.FirstOrDefault(a => a.Id == attachmentId && !a.IsDeleted);
        if (attachment is null) return new Error(ErrorCodes.AttachmentNotFound, "Attachment not found.", ErrorKind.NotFound);
        if (Status.IsFinal()) return ReadOnlyError();
        if (!CanRemoveAttachment(attachment, actor))
        {
            return Error.Forbidden("Only the uploader or an approver can remove this attachment.");
        }

        attachment.MarkDeleted(actor.UserId, now);
        UpdatedAt = now;
        Raise(new AttachmentRemoved(Id, actor.UserId, now, attachment.Id, attachment.FileName));
        return Result.Success();
    }

    // ---------------------------------------------------------------- seed import

    /// <summary>
    /// Dev-only seed import of a supplied snapshot. Does not run the workflow and invents no history:
    /// it raises a single, clearly labelled <see cref="CarSeedImported"/> event.
    /// </summary>
    public static CorrectiveActionRequest ImportSnapshot(SeedSnapshot s, DateTimeOffset importedAt)
    {
        var car = new CorrectiveActionRequest
        {
            Id = Guid.NewGuid(),
            Number = s.Number,
            Title = s.Title,
            Description = s.Description,
            Source = s.Source,
            Severity = s.Severity,
            Plant = s.Plant,
            Line = Clean(s.Line),
            PartNumber = Clean(s.PartNumber),
            InitiatorId = s.InitiatorId,
            OwnerId = s.OwnerId,
            ApproverId = s.ApproverId,
            DueDate = s.DueDate,
            Status = s.Status,
            ContainmentAction = Clean(s.ContainmentAction),
            RootCause = Clean(s.RootCause),
            CorrectiveActionPlan = Clean(s.CorrectiveActionPlan),
            VerificationNotes = Clean(s.VerificationNotes),
            CreatedAt = s.CreatedAt,
            UpdatedAt = importedAt,
            ClosedAt = s.ClosedAt,
        };

        var snapshot = System.Text.Json.JsonSerializer.Serialize(
            car.Snapshot().Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value));
        car.Raise(new CarSeedImported(car.Id, importedAt, s.Status, snapshot, Clean(s.CancellationComment)));
        return car;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>String form of every audited field (used to compute old/new values for history).</summary>
    public IReadOnlyDictionary<string, string?> Snapshot() => new Dictionary<string, string?>
    {
        [CarFields.Title] = Title,
        [CarFields.Description] = Description,
        [CarFields.Source] = Source?.ToString(),
        [CarFields.Severity] = Severity?.ToString(),
        [CarFields.Plant] = Plant,
        [CarFields.Line] = Line,
        [CarFields.PartNumber] = PartNumber,
        [CarFields.OwnerId] = OwnerId?.ToString(),
        [CarFields.ApproverId] = ApproverId?.ToString(),
        [CarFields.DueDate] = DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        [CarFields.ContainmentAction] = ContainmentAction,
        [CarFields.RootCause] = RootCause,
        [CarFields.CorrectiveActionPlan] = CorrectiveActionPlan,
        [CarFields.VerificationNotes] = VerificationNotes,
    };

    private static Error ReadOnlyError() =>
        new(ErrorCodes.ReadOnly, "Closed and Cancelled CARs are read-only.", ErrorKind.Unprocessable);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void Require(Dictionary<string, string[]> errors, string field, string? value, string label)
    {
        if (string.IsNullOrWhiteSpace(value)) errors[field] = [$"{label} is required"];
    }

    private static void ValidateLengths(Dictionary<string, string[]> errors, CarFieldUpdate u)
    {
        void Max(string field, string? value, int max)
        {
            if (value is not null && value.Trim().Length > max) errors[field] = [$"Must be {max} characters or fewer"];
        }

        Max(CarFields.Title, u.Title, CarFields.TitleMax);
        Max(CarFields.Description, u.Description, CarFields.LongTextMax);
        Max(CarFields.Plant, u.Plant, CarFields.ShortTextMax);
        Max(CarFields.Line, u.Line, CarFields.ShortTextMax);
        Max(CarFields.PartNumber, u.PartNumber, CarFields.ShortTextMax);
        Max(CarFields.ContainmentAction, u.ContainmentAction, CarFields.LongTextMax);
        Max(CarFields.RootCause, u.RootCause, CarFields.LongTextMax);
        Max(CarFields.CorrectiveActionPlan, u.CorrectiveActionPlan, CarFields.LongTextMax);
        Max(CarFields.VerificationNotes, u.VerificationNotes, CarFields.LongTextMax);
    }

    private static IEnumerable<string> Supplied(CarFieldUpdate u)
    {
        if (u.Title is not null) yield return CarFields.Title;
        if (u.Description is not null) yield return CarFields.Description;
        if (u.Source is not null) yield return CarFields.Source;
        if (u.Severity is not null) yield return CarFields.Severity;
        if (u.Plant is not null) yield return CarFields.Plant;
        if (u.Line is not null) yield return CarFields.Line;
        if (u.PartNumber is not null) yield return CarFields.PartNumber;
        if (u.OwnerId is not null) yield return CarFields.OwnerId;
        if (u.ApproverId is not null) yield return CarFields.ApproverId;
        if (u.DueDate is not null) yield return CarFields.DueDate;
        if (u.ContainmentAction is not null) yield return CarFields.ContainmentAction;
        if (u.RootCause is not null) yield return CarFields.RootCause;
        if (u.CorrectiveActionPlan is not null) yield return CarFields.CorrectiveActionPlan;
        if (u.VerificationNotes is not null) yield return CarFields.VerificationNotes;
    }
}

/// <summary>One row of the supplied seed CSV, already mapped to user ids.</summary>
public sealed record SeedSnapshot(
    string Number, string Title, string Description, CarSource Source, Severity Severity,
    string Plant, string? Line, string? PartNumber,
    Guid InitiatorId, Guid? OwnerId, Guid? ApproverId, DateOnly? DueDate,
    string? ContainmentAction, string? RootCause, string? CorrectiveActionPlan, string? VerificationNotes,
    CarStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt, string? CancellationComment);
