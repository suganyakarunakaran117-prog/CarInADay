using System.Net;
using System.Net.Http.Json;
using Car.Api.IntegrationTests.Infrastructure;
using Car.Domain.Cars;
using Car.Domain.History;
using Car.Infrastructure.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Car.Api.IntegrationTests;

/// <summary>FR-21 / gate G4 (history can't be changed) and NFR-05 (repeatable seed import).</summary>
[Collection(ApiCollection.Name)]
public sealed class AuditAndSeedTests(CarApiFactory f)
{
    private readonly ApiSteps _steps = new(f);

    [Fact]
    public async Task FR21_Database_rejects_updates_and_deletes_of_history_rows()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        await f.WithDbAsync(async db =>
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                db.Database.ExecuteSqlAsync($"UPDATE dbo.CarHistory SET Comment = 'tampered' WHERE CarId = {car.Id}"));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                db.Database.ExecuteSqlAsync($"DELETE FROM dbo.CarHistory WHERE CarId = {car.Id}"));
            return 0;
        });
        var history = await f.WithDbAsync(db => db.CarHistory.Where(h => h.CarId == car.Id).ToListAsync());
        Assert.NotEmpty(history);
        Assert.DoesNotContain(history, h => h.Comment == "tampered");
    }

    [Fact]
    public async Task FR21_The_app_cannot_modify_history_through_EF()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        await f.WithDbAsync(async db =>
        {
            var entry = await db.CarHistory.FirstAsync(h => h.CarId == car.Id);
            db.CarHistory.Remove(entry);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            return 0;
        });
    }

    [Fact]
    public async Task FR21_There_is_no_api_to_change_or_delete_history_or_cars()
    {
        var client = await f.As(ApiSteps.Approver);
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.DeleteAsync($"/api/cars/{car.Id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PutAsJsonAsync($"/api/cars/{car.Id}/history", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.DeleteAsync($"/api/cars/{car.Id}")).StatusCode);
    }

    [Fact]
    public async Task NFR05_Seed_imported_20_snapshots_with_one_seed_entry_each_and_no_notifications()
    {
        var seeded = await f.WithDbAsync(db => db.Cars.AsNoTracking().Where(c => string.Compare(c.Number, "CAR-2026-0020") <= 0 && c.Number.StartsWith("CAR-2026-00")).ToListAsync());
        Assert.Equal(20, seeded.Count);
        Assert.Equal(2, seeded.Count(c => c.Status == CarStatus.Draft));
        Assert.Equal(2, seeded.Count(c => c.Status == CarStatus.Closed));

        var ids = seeded.Select(c => c.Id).ToList();
        var seedEntries = await f.WithDbAsync(db => db.CarHistory.AsNoTracking().Where(h => ids.Contains(h.CarId)).ToListAsync());
        Assert.Equal(20, seedEntries.Count(h => h.Action == HistoryActions.SeedImport));
        Assert.DoesNotContain(seedEntries, h => h.Action == HistoryActions.StatusChanged); // no invented history
        // The import itself queues nothing (reminder runs in other tests may legitimately remind about seeded CARs later).
        string[] reminderEvents = ["Overdue", "DueSoon", "OverdueDigest"];
        Assert.False(await f.WithDbAsync(db => db.OutboxMessages.AnyAsync(o =>
            o.CarId != null && ids.Contains(o.CarId.Value) && !reminderEvents.Contains(o.EventType))));
    }

    [Fact]
    public async Task NFR05_Re_import_overwrites_nothing_and_reports_conflicts()
    {
        using var scope = f.Services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<SeedImporter>();
        var before = await f.WithDbAsync(db => db.Cars.AsNoTracking().SingleAsync(c => c.Number == "CAR-2026-0005"));

        var report = await importer.ImportAsync(await File.ReadAllTextAsync(CarApiFactory.FindRepoFile("data", "car-seed.csv")), CancellationToken.None);

        Assert.Equal(0, report.Imported);
        Assert.Equal(20, report.Skipped.Count);
        var after = await f.WithDbAsync(db => db.Cars.AsNoTracking().SingleAsync(c => c.Number == "CAR-2026-0005"));
        Assert.Equal(before.RowVersion, after.RowVersion);
    }
}
