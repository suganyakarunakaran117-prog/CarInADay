using Car.Application.Abstractions;
using Car.Application.Notifications;
using Microsoft.Extensions.Options;

namespace Car.Infrastructure.Time;

/// <summary>Business clock over <see cref="TimeProvider"/> (FakeTimeProvider in tests).</summary>
public sealed class PlantClock(TimeProvider time, IOptions<PlantOptions> options) : IPlantClock
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);

    public DateTimeOffset UtcNow => time.GetUtcNow();

    public DateOnly Today => ToPlantDate(UtcNow);

    public TimeZoneInfo Zone => _zone;

    public DateOnly ToPlantDate(DateTimeOffset utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, _zone).DateTime);
}
