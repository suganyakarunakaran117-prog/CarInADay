namespace Car.Domain.Cars;

public enum CarStatus
{
    Draft,
    Open,
    Containment,
    RootCauseAnalysis,
    CorrectiveAction,
    Verification,
    Closed,
    Cancelled,
}

public enum Severity
{
    Low,
    Medium,
    High,
    Critical,
}

/// <summary>Source of the nonconformance (requirements section 2).</summary>
public enum CarSource
{
    InternalAudit,
    CustomerComplaint,
    ProductionNonconformance,
    Supplier,
}

public static class CarSourceNames
{
    private static readonly Dictionary<CarSource, string> Display = new()
    {
        [CarSource.InternalAudit] = "Internal Audit",
        [CarSource.CustomerComplaint] = "Customer Complaint",
        [CarSource.ProductionNonconformance] = "Production Nonconformance",
        [CarSource.Supplier] = "Supplier",
    };

    public static string ToDisplay(this CarSource source) => Display[source];

    /// <summary>Parses either the enum name ("InternalAudit") or the display name ("Internal Audit").</summary>
    public static bool TryParse(string? value, out CarSource source)
    {
        source = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        foreach (var (key, display) in Display)
        {
            if (string.Equals(display, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key.ToString(), trimmed, StringComparison.OrdinalIgnoreCase))
            {
                source = key;
                return true;
            }
        }
        return false;
    }
}

public static class CarStatusExtensions
{
    public static bool IsFinal(this CarStatus status) => status is CarStatus.Closed or CarStatus.Cancelled;
}
