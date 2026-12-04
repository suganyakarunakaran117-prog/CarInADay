using Car.Application.Abstractions;
using Car.Domain.Attachments;
using Car.Domain.Cars;
using Car.Domain.Common;

namespace Car.Application.Cars;

/// <summary>Use cases for raising and working CARs. All authorization decisions are made here or in the domain, server-side.</summary>
public sealed class CarService(
    ICarRepository cars,
    IUnitOfWork unitOfWork,
    IUserDirectory users,
    ICarNumberAllocator numbers,
    IIdempotencyStore idempotency,
    IPlantClock clock)
{
    public static readonly Error ConcurrencyError = new(ErrorCodes.Concurrency,
        "This CAR was changed by someone else. Reload it and try again.", ErrorKind.Conflict);

    public async Task<Result<CarDetailDto>> CreateAsync(CreateCarRequest request, string? idempotencyKey, Actor actor, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            if (idempotencyKey.Length > 100) return Error.Validation("Idempotency-Key", "Must be 100 characters or fewer.");
            var existing = await idempotency.FindAsync(actor.UserId, idempotencyKey, ct);
            if (existing is { } existingId) return await GetAsync(existingId, actor, ct);
        }

        var assignees = await ValidateAssigneesAsync(request.OwnerId, request.ApproverId, ct);
        if (assignees.IsFailure) return assignees.Error!;

        var data = new CarFieldUpdate
        {
            Title = request.Title,
            Description = request.Description,
            Source = request.Source,
            Severity = request.Severity,
            Plant = request.Plant,
            Line = request.Line,
            PartNumber = request.PartNumber,
            OwnerId = request.OwnerId,
            ApproverId = request.ApproverId,
            DueDate = request.DueDate,
        };

        // Validate before allocating a number (gaps are allowed, but avoid them for simple mistakes).
        var precheck = CorrectiveActionRequest.Create(Guid.Empty, "pending", data, actor, clock.UtcNow);
        if (precheck.IsFailure) return precheck.Error!;

        var number = await numbers.NextAsync(clock.UtcNow, ct);
        var created = CorrectiveActionRequest.Create(Guid.NewGuid(), number, data, actor, clock.UtcNow);
        if (created.IsFailure) return created.Error!;

        cars.Add(created.Value);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            idempotency.Record(actor.UserId, idempotencyKey, created.Value.Id, clock.UtcNow);
        }

        await unitOfWork.SaveChangesAsync(ct);
        return await GetAsync(created.Value.Id, actor, ct);
    }

    public async Task<Result<CarDetailDto>> GetAsync(Guid id, Actor actor, CancellationToken ct)
    {
        var car = await cars.GetAsync(id, ct);
        if (car is null) return Error.NotFound();
        return await ToDetailAsync(car, actor, ct);
    }

    public Task<PagedResult<CarListItemDto>> ListAsync(CarListQuery query, CancellationToken ct)
    {
        var normalized = query with
        {
            Page = Math.Max(1, query.Page),
            PageSize = Math.Clamp(query.PageSize, 1, CarListQuery.MaxPageSize),
        };
        return cars.ListAsync(normalized, clock.Today, ct);
    }

    public async Task<Result<CarDetailDto>> UpdateAsync(Guid id, UpdateCarRequest request, Actor actor, CancellationToken ct)
    {
        var car = await cars.GetAsync(id, ct);
        if (car is null) return Error.NotFound();

        var rowVersion = ParseRowVersion(request.RowVersion);
        if (rowVersion.IsFailure) return rowVersion.Error!;
        cars.UseClientRowVersion(car, rowVersion.Value);

        var assignees = await ValidateAssigneesAsync(request.OwnerId, request.ApproverId, ct);
        if (assignees.IsFailure) return assignees.Error!;

        var result = car.UpdateFields(new CarFieldUpdate
        {
            Title = request.Title,
            Description = request.Description,
            Source = request.Source,
            Severity = request.Severity,
            Plant = request.Plant,
            Line = request.Line,
            PartNumber = request.PartNumber,
            OwnerId = request.OwnerId,
            ApproverId = request.ApproverId,
            DueDate = request.DueDate,
            ContainmentAction = request.ContainmentAction,
            RootCause = request.RootCause,
            CorrectiveActionPlan = request.CorrectiveActionPlan,
            VerificationNotes = request.VerificationNotes,
        }, actor, clock.UtcNow);
        if (result.IsFailure) return result.Error!;

        return await SaveAndReturnAsync(car, actor, ct);
    }

    public async Task<Result<CarDetailDto>> TransitionAsync(Guid id, TransitionRequest request, Actor actor, CancellationToken ct)
    {
        var car = await cars.GetAsync(id, ct);
        if (car is null) return Error.NotFound();

        var rowVersion = ParseRowVersion(request.RowVersion);
        if (rowVersion.IsFailure) return rowVersion.Error!;
        cars.UseClientRowVersion(car, rowVersion.Value);

        if (request.ToStatus == CarStatus.Open)
        {
            // Roles can change after a Draft was saved: re-check the assignees when opening.
            var assignees = await ValidateAssigneesAsync(car.OwnerId, car.ApproverId, ct);
            if (assignees.IsFailure && car.Status == CarStatus.Draft
                && CarWorkflow.IsActorAllowed(ActorRule.Creator, car, actor))
            {
                return assignees.Error!;
            }
        }

        var result = car.Transition(request.ToStatus, request.Comment, actor, clock.UtcNow, clock.Today);
        if (result.IsFailure) return result.Error!;

        return await SaveAndReturnAsync(car, actor, ct);
    }

    public async Task<Result<CarDetailDto>> ReassignOwnerAsync(Guid id, ReassignOwnerRequest request, Actor actor, CancellationToken ct)
    {
        var car = await cars.GetAsync(id, ct);
        if (car is null) return Error.NotFound();

        var rowVersion = ParseRowVersion(request.RowVersion);
        if (rowVersion.IsFailure) return rowVersion.Error!;
        cars.UseClientRowVersion(car, rowVersion.Value);

        if (!actor.Has(CarRole.Approver)) return Error.Forbidden("Only an approver can reassign the owner.");

        var assignees = await ValidateAssigneesAsync(request.NewOwnerId, null, ct);
        if (assignees.IsFailure) return assignees.Error!;

        var result = car.ReassignOwner(request.NewOwnerId, actor, clock.UtcNow);
        if (result.IsFailure) return result.Error!;

        return await SaveAndReturnAsync(car, actor, ct);
    }

    public async Task<Result<IReadOnlyList<HistoryEntryDto>>> GetHistoryAsync(Guid id, CancellationToken ct)
    {
        if (!await cars.ExistsAsync(id, ct)) return Error.NotFound();

        var entries = await cars.GetHistoryAsync(id, ct);
        var userIds = entries.Where(e => e.UserId.HasValue).Select(e => e.UserId!.Value).ToHashSet();
        foreach (var e in entries.Where(e => e.Field is CarFields.OwnerId or CarFields.ApproverId))
        {
            if (Guid.TryParse(e.OldValue, out var o)) userIds.Add(o);
            if (Guid.TryParse(e.NewValue, out var n)) userIds.Add(n);
        }
        var map = await users.GetManyAsync(userIds, ct);

        string? Display(string? field, string? value) =>
            field is CarFields.OwnerId or CarFields.ApproverId && Guid.TryParse(value, out var uid) && map.TryGetValue(uid, out var u)
                ? $"{u.DisplayName} <{u.Email}>"
                : value;

        IReadOnlyList<HistoryEntryDto> dto = entries
            .OrderByDescending(e => e.Timestamp).ThenByDescending(e => e.Id) // FR-22: newest first
            .Select(e => new HistoryEntryDto(
                e.Id, e.Timestamp, e.UserId is { } uid && map.TryGetValue(uid, out var u) ? Ref(u) : null,
                e.Action, e.FromStatus, e.ToStatus, e.Field,
                Display(e.Field, e.OldValue), Display(e.Field, e.NewValue), e.Comment))
            .ToList();
        return Result.Success(dto);
    }

    public async Task<IReadOnlyList<UserOptionDto>> ListUsersAsync(CarRole? role, CancellationToken ct)
    {
        var list = await users.ListAsync(role, ct);
        return list.Select(u => new UserOptionDto(u.Id, u.DisplayName, u.Email, RoleNames(u.GrantedRoles))).ToList();
    }

    // ------------------------------------------------------------------ helpers

    private async Task<Result<CarDetailDto>> SaveAndReturnAsync(CorrectiveActionRequest car, Actor actor, CancellationToken ct)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            return ConcurrencyError;
        }
        return await ToDetailAsync(car, actor, ct);
    }

    private async Task<Result> ValidateAssigneesAsync(Guid? ownerId, Guid? approverId, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (ownerId is { } o)
        {
            var owner = await users.FindAsync(o, ct);
            if (owner is null || !owner.Has(CarRole.Owner)) errors[CarFields.OwnerId] = ["The owner must be a user with the Car.Owner role."];
        }
        if (approverId is { } a)
        {
            var approver = await users.FindAsync(a, ct);
            if (approver is null || !approver.Has(CarRole.Approver)) errors[CarFields.ApproverId] = ["The approver must be a user with the Car.Approver role."];
        }
        return errors.Count == 0 ? Result.Success() : Error.Validation(errors, "One or more fields are invalid");
    }

    private static Result<byte[]> ParseRowVersion(string? rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion)) return Error.Validation("rowVersion", "rowVersion is required.");
        try
        {
            return Convert.FromBase64String(rowVersion);
        }
        catch (FormatException)
        {
            return Error.Validation("rowVersion", "rowVersion is not valid.");
        }
    }

    internal static UserRef Ref(UserInfo u) => new(u.Id, u.DisplayName, u.Email);

    public static IReadOnlyList<string> RoleNamesPublic(CarRole roles) => RoleNames(roles);

    internal static IReadOnlyList<string> RoleNames(CarRole roles)
    {
        var names = new List<string>();
        if (roles.HasFlag(CarRole.Initiator)) names.Add(CarRoleNames.Initiator);
        if (roles.HasFlag(CarRole.Owner)) names.Add(CarRoleNames.Owner);
        if (roles.HasFlag(CarRole.Approver)) names.Add(CarRoleNames.Approver);
        return names;
    }

    private async Task<CarDetailDto> ToDetailAsync(CorrectiveActionRequest car, Actor actor, CancellationToken ct)
    {
        var active = car.Attachments.Where(a => !a.IsDeleted).OrderBy(a => a.UploadedAt).ToList();
        var ids = new HashSet<Guid> { car.InitiatorId };
        if (car.OwnerId is { } o) ids.Add(o);
        if (car.ApproverId is { } a) ids.Add(a);
        foreach (var att in active) ids.Add(att.UploadedBy);
        var map = await users.GetManyAsync(ids, ct);
        UserRef? R(Guid? id) => id is { } x && map.TryGetValue(x, out var u) ? Ref(u) : null;

        var transitions = CarWorkflow.AvailableFor(car, actor)
            .Select(r => new TransitionOptionDto(r.Id, r.To, r.Label, r.CommentRequired,
                CarWorkflow.MissingFields(r, car, "n/a").Keys.ToList()))
            .ToList();

        var permissions = new CarPermissionsDto(
            CarFieldPolicy.EditableBy(car, actor).ToList(),
            transitions,
            actor.Has(CarRole.Approver) && !car.Status.IsFinal() && car.Status != CarStatus.Draft,
            car.CanAddAttachment(actor).IsSuccess || IsOnlyLimitReached(car, actor));

        return new CarDetailDto(
            car.Id, car.Number, car.Title, car.Description, car.Source, car.Severity,
            car.Plant, car.Line, car.PartNumber, car.Status,
            R(car.InitiatorId), R(car.OwnerId), R(car.ApproverId), car.DueDate, car.IsOverdue(clock.Today),
            car.ContainmentAction, car.RootCause, car.CorrectiveActionPlan, car.VerificationNotes,
            car.CreatedAt, car.UpdatedAt, car.ClosedAt,
            Convert.ToBase64String(car.RowVersion),
            active.Select(att => ToDto(att, R(att.UploadedBy), car.CanRemoveAttachment(att, actor))).ToList(),
            permissions);
    }

    private static bool IsOnlyLimitReached(CorrectiveActionRequest car, Actor actor) =>
        car.CanAddAttachment(actor).Error?.Code == ErrorCodes.FileLimitReached;

    internal static AttachmentDto ToDto(Attachment a, UserRef? uploadedBy, bool canRemove) =>
        new(a.Id, a.CarId, a.FileName, a.ContentType, a.SizeBytes, uploadedBy, a.UploadedAt, canRemove);
}
