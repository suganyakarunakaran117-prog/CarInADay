using Car.Application.Abstractions;
using Car.Application.Cars;
using Car.Application.Dashboard;
using Car.Domain.Attachments;
using Car.Domain.Cars;
using Car.Domain.History;
using Car.Domain.Notifications;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Car.Infrastructure.Persistence;

public sealed class EfCarRepository(CarDbContext db) : ICarRepository
{
    public Task<CorrectiveActionRequest?> GetAsync(Guid id, CancellationToken ct) =>
        db.Cars.Include(c => c.Attachments).FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<Attachment?> FindAttachmentAsync(Guid attachmentId, CancellationToken ct) =>
        db.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == attachmentId, ct);

    public void Add(CorrectiveActionRequest car) => db.Cars.Add(car);

    public void UseClientRowVersion(CorrectiveActionRequest car, byte[] rowVersion) =>
        db.Entry(car).Property(c => c.RowVersion).OriginalValue = rowVersion;

    public Task<bool> ExistsAsync(Guid id, CancellationToken ct) => db.Cars.AnyAsync(c => c.Id == id, ct);

    public async Task<IReadOnlyList<CarHistoryEntry>> GetHistoryAsync(Guid carId, CancellationToken ct) =>
        await db.CarHistory.AsNoTracking().Where(h => h.CarId == carId).ToListAsync(ct);

    public async Task<IReadOnlyList<CorrectiveActionRequest>> GetRemindableAsync(DateOnly dueOnOrBefore, CancellationToken ct) =>
        await db.Cars.AsNoTracking()
            .Where(c => c.Status != CarStatus.Draft && c.Status != CarStatus.Closed && c.Status != CarStatus.Cancelled)
            .Where(c => c.OwnerId != null && c.DueDate != null && c.DueDate <= dueOnOrBefore)
            .ToListAsync(ct);

    private IQueryable<CorrectiveActionRequest> Filter(CarListQuery q, DateOnly today)
    {
        var query = db.Cars.AsNoTracking();
        if (q.Status is { } status) query = query.Where(c => c.Status == status);
        if (q.Severity is { } severity) query = query.Where(c => c.Severity == severity);
        if (!string.IsNullOrWhiteSpace(q.Plant)) query = query.Where(c => c.Plant == q.Plant);
        if (q.OwnerId is { } owner) query = query.Where(c => c.OwnerId == owner);
        if (q.Overdue == true) query = query.Where(OverdueExpr(today));
        if (q.Overdue == false) query = query.Where(c => !(c.DueDate != null && c.DueDate < today && c.Status != CarStatus.Closed && c.Status != CarStatus.Cancelled));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            query = query.Where(c => c.Number.Contains(s) || c.Title.Contains(s) || (c.PartNumber != null && c.PartNumber.Contains(s)));
        }
        return query;
    }

    /// <summary>FR-31 overdue definition, shared by the list filter and the dashboard.</summary>
    private static System.Linq.Expressions.Expression<Func<CorrectiveActionRequest, bool>> OverdueExpr(DateOnly today) =>
        c => c.DueDate != null && c.DueDate < today && c.Status != CarStatus.Closed && c.Status != CarStatus.Cancelled;

    public async Task<PagedResult<CarListItemDto>> ListAsync(CarListQuery q, DateOnly today, CancellationToken ct)
    {
        var query = Filter(q, today);
        var total = await query.CountAsync(ct);

        query = q.Sort switch
        {
            "dueDate" => query.OrderBy(c => c.DueDate == null).ThenBy(c => c.DueDate).ThenBy(c => c.Number),
            "-dueDate" => query.OrderByDescending(c => c.DueDate).ThenBy(c => c.Number),
            "createdAt" => query.OrderBy(c => c.CreatedAt),
            _ => query.OrderByDescending(c => c.CreatedAt),
        };

        var page = await query.Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToListAsync(ct);
        var ownerIds = page.Where(c => c.OwnerId.HasValue).Select(c => c.OwnerId!.Value).Distinct().ToList();
        var owners = await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        var items = page.Select(c => new CarListItemDto(
            c.Id, c.Number, c.Title, c.Status, c.Severity, c.Source, c.Plant, c.Line, c.PartNumber, c.OwnerId,
            c.OwnerId is { } o && owners.TryGetValue(o, out var name) ? name : null,
            c.DueDate, c.IsOverdue(today), c.CreatedAt)).ToList();
        return new PagedResult<CarListItemDto>(items, q.Page, q.PageSize, total);
    }

    public async Task<DashboardDto> GetDashboardAsync(DashboardQuery query, DateOnly today, CancellationToken ct)
    {
        var cars = db.Cars.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Plant)) cars = cars.Where(c => c.Plant == query.Plant);
        if (query.Severity is { } sev) cars = cars.Where(c => c.Severity == sev);

        var byStatus = await cars.GroupBy(c => c.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var bySeverity = await cars.Where(c => c.Status != CarStatus.Closed && c.Status != CarStatus.Cancelled)
            .GroupBy(c => c.Severity).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var overdue = await cars.CountAsync(OverdueExpr(today), ct);

        var statusMap = Enum.GetValues<CarStatus>().ToDictionary(s => s.ToString(), s => byStatus.FirstOrDefault(x => x.Key == s)?.Count ?? 0);
        var severityMap = Enum.GetValues<Severity>().ToDictionary(s => s.ToString(), s => bySeverity.FirstOrDefault(x => x.Key == s)?.Count ?? 0);
        var closed = statusMap[nameof(CarStatus.Closed)];
        var cancelled = statusMap[nameof(CarStatus.Cancelled)];
        var total = statusMap.Values.Sum();
        return new DashboardDto(total, total - closed - cancelled, closed, cancelled, overdue, statusMap, severityMap);
    }
}

public sealed class EfUnitOfWork(CarDbContext db) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(ex);
        }
    }
}

public sealed class EfUserDirectory(CarDbContext db) : IUserDirectory
{
    public async Task<UserInfo?> FindAsync(Guid id, CancellationToken ct) =>
        (await GetManyAsync([id], ct)).GetValueOrDefault(id);

    public async Task<IReadOnlyDictionary<Guid, UserInfo>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return new Dictionary<Guid, UserInfo>();
        return (await Load(db.Users.Where(u => list.Contains(u.Id)), ct)).ToDictionary(u => u.Id);
    }

    public async Task<IReadOnlyList<UserInfo>> ListAsync(CarRole? withRole, CancellationToken ct)
    {
        var all = await Load(db.Users, ct);
        return all.Where(u => u.GrantedRoles != CarRole.None)
            .Where(u => withRole is null || u.Has(withRole.Value))
            .OrderBy(u => u.DisplayName).ToList();
    }

    private async Task<List<UserInfo>> Load(IQueryable<Identity.AppUser> users, CancellationToken ct)
    {
        var rows = await (from u in users.AsNoTracking()
                          join ur in db.UserRoles on u.Id equals ur.UserId into urs
                          from ur in urs.DefaultIfEmpty()
                          join r in db.Roles on ur.RoleId equals r.Id into rs
                          from r in rs.DefaultIfEmpty()
                          select new { u.Id, u.DisplayName, u.Email, RoleName = r != null ? r.Name : null })
            .ToListAsync(ct);

        return rows.GroupBy(x => x.Id).Select(g =>
        {
            var first = g.First();
            var roles = CarRoleNames.FromNames(g.Where(x => x.RoleName != null).Select(x => x.RoleName!));
            return new UserInfo(first.Id, first.DisplayName, first.Email ?? string.Empty, roles);
        }).ToList();
    }
}

/// <summary>CAR numbers come from a SQL Server SEQUENCE: atomic and safe under concurrent requests (never max+1).</summary>
public sealed class SqlCarNumberAllocator(CarDbContext db) : ICarNumberAllocator
{
    public async Task<string> NextAsync(DateTimeOffset now, CancellationToken ct)
    {
        var next = await NextValueAsync(ct);
        return Format(now.UtcDateTime.Year, next);
    }

    public static string Format(int year, long sequence) => $"CAR-{year:D4}-{sequence:D4}";

    /// <summary>Advances the sequence so the next value is greater than <paramref name="highestUsed"/> (seed reconciliation).</summary>
    public async Task EnsureAboveAsync(long highestUsed, CancellationToken ct)
    {
        var lastUsed = (await db.Database
            .SqlQuery<long>($"SELECT CAST(ISNULL(last_used_value, 0) AS bigint) AS [Value] FROM sys.sequences WHERE name = {CarDbContext.CarNumberSequence}")
            .ToListAsync(ct)).Single();
        while (lastUsed < highestUsed)
        {
            lastUsed = await NextValueAsync(ct);
        }
    }

    // NEXT VALUE FOR can't be composed into a subquery, so materialise the raw query as-is (no SingleAsync).
    private async Task<long> NextValueAsync(CancellationToken ct) =>
        (await db.Database.SqlQuery<long>($"SELECT NEXT VALUE FOR dbo.CarNumberSequence AS [Value]").ToListAsync(ct)).Single();
}

public sealed class EfIdempotencyStore(CarDbContext db) : IIdempotencyStore
{
    public async Task<Guid?> FindAsync(Guid userId, string key, CancellationToken ct) =>
        await db.IdempotencyRecords.AsNoTracking()
            .Where(r => r.UserId == userId && r.Key == key)
            .Select(r => (Guid?)r.CarId)
            .FirstOrDefaultAsync(ct);

    public void Record(Guid userId, string key, Guid carId, DateTimeOffset at) =>
        db.IdempotencyRecords.Add(new IdempotencyRecord { UserId = userId, Key = key, CarId = carId, CreatedAt = at });
}

public sealed class EfNotificationOutbox(CarDbContext db) : INotificationOutbox
{
    public async Task<int> EnqueueIfNewAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken ct)
    {
        if (messages.Count == 0) return 0;
        var keys = messages.Select(m => m.DedupKey).ToList();
        var existing = (await db.OutboxMessages.AsNoTracking().Where(o => keys.Contains(o.DedupKey))
            .Select(o => o.DedupKey).ToListAsync(ct)).ToHashSet();

        var inserted = 0;
        foreach (var message in messages.Where(m => !existing.Contains(m.DedupKey)).DistinctBy(m => m.DedupKey))
        {
            db.OutboxMessages.Add(message);
            try
            {
                await db.SaveChangesAsync(ct);
                inserted++;
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                // Another run inserted the same logical notification first: that's the dedup working.
                db.Entry(message).State = EntityState.Detached;
            }
        }
        return inserted;
    }
}
