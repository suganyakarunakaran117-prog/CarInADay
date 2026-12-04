namespace Car.Domain.Cars;

/// <summary>Application-managed CAR roles. Approver includes Owner, Owner includes Initiator.</summary>
[Flags]
public enum CarRole
{
    None = 0,
    Initiator = 1,
    Owner = 2,
    Approver = 4,
}

public static class CarRoleNames
{
    public const string Initiator = "Car.Initiator";
    public const string Owner = "Car.Owner";
    public const string Approver = "Car.Approver";

    public static IReadOnlyList<string> All { get; } = [Initiator, Owner, Approver];

    public static CarRole FromNames(IEnumerable<string> roleNames)
    {
        var granted = CarRole.None;
        foreach (var name in roleNames)
        {
            granted |= name switch
            {
                Initiator => CarRole.Initiator,
                Owner => CarRole.Owner,
                Approver => CarRole.Approver,
                _ => CarRole.None,
            };
        }
        return granted;
    }

    /// <summary>Expands role inheritance: Approver ⇒ Owner ⇒ Initiator.</summary>
    public static CarRole Effective(CarRole granted)
    {
        var effective = granted;
        if (effective.HasFlag(CarRole.Approver)) effective |= CarRole.Owner;
        if (effective.HasFlag(CarRole.Owner)) effective |= CarRole.Initiator;
        return effective;
    }
}

/// <summary>The authenticated user performing an action. Built on the server from the validated principal.</summary>
public sealed record Actor
{
    public Actor(Guid userId, CarRole grantedRoles)
    {
        UserId = userId;
        Roles = CarRoleNames.Effective(grantedRoles);
    }

    public Guid UserId { get; }

    /// <summary>Effective roles (inheritance already applied).</summary>
    public CarRole Roles { get; }

    public bool Has(CarRole role) => role != CarRole.None && (Roles & role) == role;

    public bool HasAnyCarRole => Roles != CarRole.None;
}
