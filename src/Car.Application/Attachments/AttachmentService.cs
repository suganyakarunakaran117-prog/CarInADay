using Car.Application.Abstractions;
using Car.Application.Cars;
using Car.Domain.Attachments;
using Car.Domain.Cars;
using Car.Domain.Common;
using Microsoft.Extensions.Logging;

namespace Car.Application.Attachments;

public sealed record AttachmentDownload(string FileName, string ContentType, long SizeBytes, Stream Content);

/// <summary>
/// Upload pipeline: authorise → extension allow-list → stream to private staging (size-capped) →
/// signature check → commit under a GUID name → save metadata + history in one transaction.
/// Rejected uploads leave no row and no permanent file; a failed DB save removes the committed file.
/// </summary>
public sealed class AttachmentService(
    ICarRepository cars,
    IUnitOfWork unitOfWork,
    IUserDirectory users,
    IAttachmentStore store,
    IFileTypeInspector inspector,
    IPlantClock clock,
    ILogger<AttachmentService> logger)
{
    public static readonly Error TooLarge = new(ErrorCodes.FileTooLarge,
        $"Files can be at most {AttachmentRules.MaxFileBytes / (1024 * 1024)} MB.", ErrorKind.TooLarge);

    public static Error TypeNotAllowed(string detail) => new(ErrorCodes.FileTypeNotAllowed,
        $"{detail} Allowed types: JPG, PNG, HEIC, PDF, DOCX, XLSX, PPTX, TXT, CSV.", ErrorKind.UnsupportedType);

    public async Task<Result<AttachmentDto>> UploadAsync(Guid carId, string? fileName, Stream content, Actor actor, CancellationToken ct)
    {
        var car = await cars.GetAsync(carId, ct);
        if (car is null) return Error.NotFound();

        var permission = car.CanAddAttachment(actor);
        if (permission.IsFailure) return permission.Error!;

        if (!AttachmentRules.TryGetAllowedType(fileName, out var allowed))
        {
            return TypeNotAllowed("This file type is not allowed.");
        }

        var staged = await store.StageAsync(content, AttachmentRules.MaxFileBytes, ct);
        var committedName = (string?)null;
        try
        {
            if (staged.ExceededLimit) return TooLarge;
            if (staged.SizeBytes == 0) return Error.Validation("file", "The file is empty.");

            await using (var check = store.OpenStaged(staged))
            {
                if (!await inspector.MatchesAsync(check, allowed.Kind, ct))
                {
                    return TypeNotAllowed("The file content does not match its extension.");
                }
            }

            var id = Guid.NewGuid();
            var storedName = $"{carId:N}/{id:N}";
            var attachment = Attachment.Create(id, carId, fileName!, allowed.ContentType, staged.SizeBytes,
                staged.Sha256, storedName, actor.UserId, clock.UtcNow);

            var added = car.AddAttachment(attachment, actor, clock.UtcNow);
            if (added.IsFailure) return added.Error!;

            await store.CommitAsync(staged, storedName, ct);
            committedName = storedName;

            try
            {
                await unitOfWork.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                // Compensate: never leave an orphaned file when the metadata/history wasn't saved.
                logger.LogWarning(ex, "Attachment save failed for CAR {CarNumber}; removing stored file", car.Number);
                await store.DeleteCommittedAsync(storedName);
                if (ex is ConcurrencyConflictException) return CarService.ConcurrencyError;
                throw;
            }

            var uploader = await users.FindAsync(actor.UserId, ct);
            return CarService.ToDto(attachment, uploader is null ? null : CarService.Ref(uploader),
                car.CanRemoveAttachment(attachment, actor));
        }
        finally
        {
            if (committedName is null) await store.DiscardAsync(staged);
        }
    }

    public async Task<Result<IReadOnlyList<AttachmentDto>>> ListAsync(Guid carId, Actor actor, CancellationToken ct)
    {
        var car = await cars.GetAsync(carId, ct);
        if (car is null) return Error.NotFound();

        var active = car.Attachments.Where(a => !a.IsDeleted).OrderBy(a => a.UploadedAt).ToList();
        var map = await users.GetManyAsync(active.Select(a => a.UploadedBy), ct);
        IReadOnlyList<AttachmentDto> list = active
            .Select(a => CarService.ToDto(a, map.TryGetValue(a.UploadedBy, out var u) ? CarService.Ref(u) : null,
                car.CanRemoveAttachment(a, actor)))
            .ToList();
        return Result.Success(list);
    }

    /// <summary>Any user with a CAR role can download (FR-54); removed attachments are hidden (404).</summary>
    public async Task<Result<AttachmentDownload>> DownloadAsync(Guid attachmentId, Actor actor, CancellationToken ct)
    {
        if (!actor.HasAnyCarRole) return new Error(ErrorCodes.AuthNoRole, "You have no CAR role.", ErrorKind.NoRole);

        var attachment = await cars.FindAttachmentAsync(attachmentId, ct);
        if (attachment is null || attachment.IsDeleted)
        {
            return new Error(ErrorCodes.AttachmentNotFound, "Attachment not found.", ErrorKind.NotFound);
        }

        var stream = await store.OpenReadAsync(attachment.StoredName, ct);
        return new AttachmentDownload(attachment.FileName, attachment.ContentType, attachment.SizeBytes, stream);
    }

    public async Task<Result> RemoveAsync(Guid attachmentId, Actor actor, CancellationToken ct)
    {
        var attachment = await cars.FindAttachmentAsync(attachmentId, ct);
        if (attachment is null || attachment.IsDeleted)
        {
            return new Error(ErrorCodes.AttachmentNotFound, "Attachment not found.", ErrorKind.NotFound);
        }

        var car = await cars.GetAsync(attachment.CarId, ct);
        if (car is null) return Error.NotFound();

        var result = car.RemoveAttachment(attachmentId, actor, clock.UtcNow);
        if (result.IsFailure) return result;

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            return CarService.ConcurrencyError;
        }
        return Result.Success();
    }
}
