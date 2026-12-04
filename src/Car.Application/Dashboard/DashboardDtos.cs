using Car.Domain.Cars;

namespace Car.Application.Dashboard;

public sealed record DashboardQuery(string? Plant = null, Severity? Severity = null);

/// <summary>FR-31 counts. "Open" = any status except Closed/Cancelled. Overdue uses the same rule as the list filter.</summary>
public sealed record DashboardDto(
    int Total,
    int Open,
    int Closed,
    int Cancelled,
    int Overdue,
    IReadOnlyDictionary<string, int> ByStatus,
    IReadOnlyDictionary<string, int> BySeverity);
