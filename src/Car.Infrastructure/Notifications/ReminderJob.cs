using System.Globalization;
using Car.Application.Abstractions;
using Car.Application.Notifications;
using Car.Application.Reminders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Car.Infrastructure.Notifications;

/// <summary>
/// Runs the reminder pass once a day at the plant's reminder time (default 07:00), driven by TimeProvider.
/// On startup it catches up if today's run time has already passed (safe: dedup keys include the date).
/// Runs only while the local app is running.
/// </summary>
public sealed class ReminderJob(
    IServiceScopeFactory scopes,
    IOptions<PlantOptions> plantOptions,
    TimeProvider time,
    ILogger<ReminderJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(plantOptions.Value.TimeZone);
        var runAt = TimeOnly.ParseExact(plantOptions.Value.ReminderTime, "HH:mm", CultureInfo.InvariantCulture);

        // Catch up if the app starts after today's run time (dedup keys make a repeat run harmless).
        var localNow = TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone);
        if (TimeOnly.FromDateTime(localNow.DateTime) >= runAt) await RunSafelyAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            localNow = TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone);
            var today = DateOnly.FromDateTime(localNow.DateTime);
            var nextLocal = (TimeOnly.FromDateTime(localNow.DateTime) >= runAt ? today.AddDays(1) : today).ToDateTime(runAt);
            var delay = TimeZoneInfo.ConvertTimeToUtc(nextLocal, zone) - time.GetUtcNow().UtcDateTime;
            try
            {
                await Task.Delay(delay > TimeSpan.Zero ? delay : TimeSpan.FromSeconds(1), time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            await RunSafelyAsync(stoppingToken);
        }
    }

    private async Task RunSafelyAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var clock = scope.ServiceProvider.GetRequiredService<IPlantClock>();
            var reminders = scope.ServiceProvider.GetRequiredService<ReminderService>();
            var result = await reminders.RunAsync(clock.Today, ct);
            logger.LogInformation("Reminder run for {PlantDate}: {DueSoon} due soon, {Overdue} overdue, {Queued} new notifications",
                result.PlantDate, result.DueSoonCars, result.OverdueCars, result.MessagesQueued);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Reminder run failed");
        }
    }
}
