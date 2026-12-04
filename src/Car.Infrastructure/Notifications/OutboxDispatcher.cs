using System.Diagnostics.Metrics;
using Car.Application.Abstractions;
using Car.Application.Notifications;
using Car.Domain.Notifications;
using Car.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Car.Infrastructure.Notifications;

/// <summary>
/// Single-instance background dispatcher. Sends due outbox rows and records SentAt or the error, retrying with
/// exponential back-off. Delivery is at-least-once. A failure here never affects the user's (already committed) action.
/// </summary>
public sealed partial class OutboxDispatcher(
    IServiceScopeFactory scopes,
    IOptions<NotificationOptions> options,
    TimeProvider time,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private static readonly Meter Meter = new("Car.Notifications");
    private static readonly Counter<long> Sent = Meter.CreateCounter<long>("car.notifications.sent");
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("car.notifications.failed_attempts");
    private static readonly Counter<long> Exhausted = Meter.CreateCounter<long>("car.notifications.exhausted");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, options.Value.PollIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogDispatchLoopError(logger, ex);
            }

            try
            {
                await Task.Delay(interval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Processes one batch of due messages. Returns the number processed (sent or failed).</summary>
    public async Task<int> DispatchOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CarDbContext>();
        var email = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var teams = scope.ServiceProvider.GetRequiredService<ITeamsSender>();
        var opts = options.Value;

        var now = time.GetUtcNow();
        var batch = await db.OutboxMessages
            .Where(m => m.Status == OutboxStatus.Pending && m.NextAttemptAt <= now)
            .OrderBy(m => m.CreatedAt)
            .Take(opts.BatchSize)
            .ToListAsync(ct);

        foreach (var message in batch)
        {
            try
            {
                var payload = NotificationComposer.Deserialize(message.PayloadJson);
                if (message.Channel == NotificationChannel.Email)
                {
                    await email.SendAsync(NotificationComposer.RenderEmail(message.Recipient, payload), ct);
                }
                else
                {
                    await teams.PostAsync(NotificationComposer.RenderTeamsCard(message.Recipient, payload), ct);
                }
                message.MarkSent(time.GetUtcNow());
                Sent.Add(1);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.MarkFailed($"{ex.GetType().Name}: {ex.Message}", time.GetUtcNow(), opts.MaxAttempts,
                    TimeSpan.FromSeconds(opts.BaseRetryDelaySeconds));
                Failures.Add(1);
                if (message.Status == OutboxStatus.Failed)
                {
                    Exhausted.Add(1);
                    LogExhausted(logger, message.Id, message.EventType, message.Attempts);
                }
                else
                {
                    LogRetry(logger, message.Id, message.EventType, message.Attempts, message.NextAttemptAt);
                }
            }

            // Persist after each message so a crash doesn't resend the whole batch.
            await db.SaveChangesAsync(ct);
        }
        return batch.Count;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox dispatch loop failed")]
    private static partial void LogDispatchLoopError(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Notification {MessageId} ({EventType}) exhausted its retries after {Attempts} attempts")]
    private static partial void LogExhausted(ILogger logger, Guid messageId, string eventType, int attempts);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification {MessageId} ({EventType}) failed attempt {Attempts}; next attempt at {NextAttemptAt}")]
    private static partial void LogRetry(ILogger logger, Guid messageId, string eventType, int attempts, DateTimeOffset nextAttemptAt);
}
