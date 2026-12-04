using Car.Application.Abstractions;
using Car.Domain.Notifications;
using Car.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Car.Infrastructure.Health;

public sealed class AttachmentStoreHealthCheck(IAttachmentStore store) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await store.IsReadyAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Attachment store is not writable.");
}

/// <summary>Degraded when notifications have stopped going out: exhausted rows or the oldest unsent row is older than 15 minutes.</summary>
public sealed class OutboxHealthCheck(CarDbContext db, TimeProvider time) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var exhausted = await db.OutboxMessages.CountAsync(m => m.Status == OutboxStatus.Failed, ct);
        var threshold = time.GetUtcNow().AddMinutes(-15);
        var stale = await db.OutboxMessages.CountAsync(m => m.Status == OutboxStatus.Pending && m.CreatedAt < threshold, ct);
        var data = new Dictionary<string, object> { ["exhausted"] = exhausted, ["pendingOlderThan15Min"] = stale };
        return exhausted > 0 || stale > 0
            ? HealthCheckResult.Degraded("Notifications are failing or delayed.", data: data)
            : HealthCheckResult.Healthy(data: data);
    }
}
