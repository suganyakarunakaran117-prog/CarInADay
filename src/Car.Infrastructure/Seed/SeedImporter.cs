using System.Globalization;
using System.Text.RegularExpressions;
using Car.Domain.Cars;
using Car.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Car.Infrastructure.Seed;

public sealed record SeedImportReport(int Imported, IReadOnlyList<string> Skipped, IReadOnlyList<string> Errors, long SequenceAtLeast)
{
    public bool HasErrors => Errors.Count > 0;
}

/// <summary>
/// Dev-only, repeatable import of the supplied synthetic snapshots (car-seed.csv).
/// - keeps supplied numbers and statuses; never overwrites an existing CAR (reports a conflict instead)
/// - writes one clearly labelled SeedImport history entry per CAR; invents no transitions
/// - sends no notifications (no notification rule exists for the seed-import event)
/// - reconciles the CAR number sequence so new numbers never collide
/// </summary>
public sealed partial class SeedImporter(CarDbContext db, SqlCarNumberAllocator allocator, TimeProvider time)
{
    [GeneratedRegex(@"^CAR-\d{4}-(\d{4,})$")]
    private static partial Regex NumberPattern();

    public async Task<SeedImportReport> ImportAsync(string csvText, CancellationToken ct)
    {
        var rows = CsvReader.Parse(csvText);
        var skipped = new List<string>();
        var errors = new List<string>();
        var imported = 0;

        var users = await db.Users.AsNoTracking()
            .Where(u => u.NormalizedEmail != null)
            .ToDictionaryAsync(u => u.NormalizedEmail!, u => u.Id, ct);
        var existing = (await db.Cars.AsNoTracking().Select(c => c.Number).ToListAsync(ct)).ToHashSet();

        foreach (var row in rows)
        {
            var number = row.GetValueOrDefault("Number")?.Trim() ?? string.Empty;
            if (!NumberPattern().IsMatch(number))
            {
                errors.Add($"Row with number '{number}': invalid CAR number.");
                continue;
            }
            if (existing.Contains(number))
            {
                skipped.Add($"{number}: already exists, not overwritten.");
                continue;
            }

            var parse = TryMap(row, users, out var snapshot);
            if (parse is not null)
            {
                errors.Add($"{number}: {parse}");
                continue;
            }

            var car = CorrectiveActionRequest.ImportSnapshot(snapshot!, time.GetUtcNow());
            db.Cars.Add(car);
            await db.SaveChangesAsync(ct); // per row, so one bad row doesn't block the rest
            existing.Add(number);
            imported++;
        }

        var highest = existing.Select(n => NumberPattern().Match(n)).Where(m => m.Success)
            .Select(m => long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        await allocator.EnsureAboveAsync(highest, ct);

        return new SeedImportReport(imported, skipped, errors, highest + 1);
    }

    private static string? TryMap(Dictionary<string, string> r, Dictionary<string, Guid> users, out SeedSnapshot? snapshot)
    {
        snapshot = null;
        string? S(string key) => string.IsNullOrWhiteSpace(r.GetValueOrDefault(key)) ? null : r[key].Trim();

        Guid? User(string key, out string? error)
        {
            error = null;
            var email = S(key);
            if (email is null) return null;
            if (users.TryGetValue(email.ToUpperInvariant(), out var id)) return id;
            error = $"user '{email}' is not provisioned (run 'users provision' first).";
            return null;
        }

        if (!CarSourceNames.TryParse(S("Source"), out var source)) return $"unknown source '{S("Source")}'.";
        if (!Enum.TryParse<Severity>(S("Severity"), true, out var severity)) return $"unknown severity '{S("Severity")}'.";
        if (!Enum.TryParse<CarStatus>(S("Status"), true, out var status)) return $"unknown status '{S("Status")}'.";
        if (S("Title") is null || S("Description") is null || S("Plant") is null) return "title, description and plant are required.";

        var initiator = User("Initiator", out var e1);
        var owner = User("Owner", out var e2);
        var approver = User("Approver", out var e3);
        var userError = e1 ?? e2 ?? e3;
        if (userError is not null) return userError;
        if (initiator is null) return "initiator is required.";

        DateOnly? due = null;
        if (S("DueDate") is { } d)
        {
            if (!DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return $"invalid due date '{d}'.";
            due = parsed;
        }
        if (!DateTimeOffset.TryParse(S("CreatedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var created))
        {
            return "invalid CreatedAt.";
        }
        DateTimeOffset? closed = null;
        if (S("ClosedAt") is { } c)
        {
            if (!DateTimeOffset.TryParse(c, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)) return "invalid ClosedAt.";
            closed = parsed;
        }

        snapshot = new SeedSnapshot(
            S("Number")!, S("Title")!, S("Description")!, source, severity, S("Plant")!, S("Line"), S("PartNumber"),
            initiator.Value, owner, approver, due,
            S("ContainmentAction"), S("RootCause"), S("CorrectiveActionPlan"), S("VerificationNotes"),
            status, created, closed, S("CancellationComment"));
        return null;
    }
}
