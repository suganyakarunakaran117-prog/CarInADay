using Car.Application.Abstractions;

namespace Car.Application.Dashboard;

public sealed class DashboardService(ICarRepository cars, IPlantClock clock)
{
    public Task<DashboardDto> GetAsync(DashboardQuery query, CancellationToken ct) =>
        cars.GetDashboardAsync(query, clock.Today, ct);
}
