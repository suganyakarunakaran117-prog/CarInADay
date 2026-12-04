using Car.Application.Cars;
using Car.Application.Dashboard;
using Car.Domain.Attachments;
using Car.Domain.Cars;
using Car.Domain.History;
using Car.Domain.Notifications;

namespace Car.Application.Abstractions;

/// <summary>Clock for business rules. Built on <see cref="TimeProvider"/> so tests can control time.</summary>
public interface IPlantClock
{
    DateTimeOffset UtcNow { get; }

    /// <summary>Today's date in the plant's time zone (due dates are plant-local).</summary>
    DateOnly Today { get; }

    DateOnly ToPlantDate(DateTimeOffset utc);
}

public interface ICarRepository
{
    /// <summary>Loads the aggregate including its attachments, tracked for update.</summary>
    Task<CorrectiveActionRequest?> GetAsync(Guid id, CancellationToken ct);

    Task<Attachment?> FindAttachmentAsync(Guid attachmentId, CancellationToken ct);

    void Add(CorrectiveActionRequest car);

    /// <summary>Sets the concurrency token the client last saw, so a stale update fails with 409.</summary>
    void UseClientRowVersion(CorrectiveActionRequest car, byte[] rowVersion);

    Task<PagedResult<CarListItemDto>> ListAsync(CarListQuery query, DateOnly plantToday, CancellationToken ct);

    Task<DashboardDto> GetDashboardAsync(DashboardQuery query, DateOnly plantToday, CancellationToken ct);

    Task<IReadOnlyList<CarHistoryEntry>> GetHistoryAsync(Guid carId, CancellationToken ct);

    /// <summary>Non-final, non-Draft CARs with an owner and a due date on or before <paramref name="dueOnOrBefore"/>.</summary>
    Task<IReadOnlyList<CorrectiveActionRequest>> GetRemindableAsync(DateOnly dueOnOrBefore, CancellationToken ct);

    Task<bool> ExistsAsync(Guid id, CancellationToken ct);
}

public interface IUnitOfWork
{
    /// <summary>Saves aggregate changes, audit history and outbox rows in one transaction.</summary>
    /// <exception cref="ConcurrencyConflictException">The CAR changed since the client loaded it.</exception>
    Task SaveChangesAsync(CancellationToken ct);
}

public sealed class ConcurrencyConflictException(Exception inner)
    : Exception("The CAR was changed by someone else.", inner);

public sealed record UserInfo(Guid Id, string DisplayName, string Email, CarRole GrantedRoles)
{
    public CarRole EffectiveRoles => CarRoleNames.Effective(GrantedRoles);
    public bool Has(CarRole role) => (EffectiveRoles & role) == role && role != CarRole.None;
}

public interface IUserDirectory
{
    Task<UserInfo?> FindAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, UserInfo>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct);
    Task<IReadOnlyList<UserInfo>> ListAsync(CarRole? withRole, CancellationToken ct);
}

public interface ICarNumberAllocator
{
    /// <summary>Allocates the next CAR number from a database sequence (safe under concurrency).</summary>
    Task<string> NextAsync(DateTimeOffset now, CancellationToken ct);
}

public interface IIdempotencyStore
{
    Task<Guid?> FindAsync(Guid userId, string key, CancellationToken ct);
    void Record(Guid userId, string key, Guid carId, DateTimeOffset at);
}

/// <summary>A file streamed to temporary private storage, not yet visible as an attachment.</summary>
public sealed record StagedFile(string Token, long SizeBytes, string Sha256, bool ExceededLimit);

/// <summary>Private attachment storage (local files or blob). Stored names are GUID paths only.</summary>
public interface IAttachmentStore
{
    /// <summary>Streams <paramref name="content"/> to a private staging area, stopping once it exceeds <paramref name="maxBytes"/>.</summary>
    Task<StagedFile> StageAsync(Stream content, long maxBytes, CancellationToken ct);

    Stream OpenStaged(StagedFile staged);

    /// <summary>Moves a validated staged file to its permanent GUID-based name.</summary>
    Task CommitAsync(StagedFile staged, string storedName, CancellationToken ct);

    Task DiscardAsync(StagedFile staged);

    Task<Stream> OpenReadAsync(string storedName, CancellationToken ct);

    /// <summary>Compensation only: removes a committed file when the database save failed.</summary>
    Task DeleteCommittedAsync(string storedName);

    Task<bool> IsReadyAsync(CancellationToken ct);
}

public interface IFileTypeInspector
{
    /// <summary>True if the content's signature matches the expected kind (magic bytes / container check).</summary>
    Task<bool> MatchesAsync(Stream content, FileKind expected, CancellationToken ct);
}

public sealed record EmailMessage(string To, string Subject, string HtmlBody, string PlainTextBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

public sealed record TeamsCard(string ChannelKey, string Title, string AdaptiveCardJson);

public interface ITeamsSender
{
    Task PostAsync(TeamsCard card, CancellationToken ct);
}

public interface INotificationOutbox
{
    /// <summary>Inserts messages whose dedup key isn't already present. Returns the number inserted.</summary>
    Task<int> EnqueueIfNewAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken ct);
}
