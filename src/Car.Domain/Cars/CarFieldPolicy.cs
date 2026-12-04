namespace Car.Domain.Cars;

/// <summary>Values supplied for a partial update. Null = not supplied; empty string clears an optional text field.</summary>
public sealed record CarFieldUpdate
{
    public string? Title { get; init; }
    public string? Description { get; init; }
    public CarSource? Source { get; init; }
    public Severity? Severity { get; init; }
    public string? Plant { get; init; }
    public string? Line { get; init; }
    public string? PartNumber { get; init; }
    public Guid? OwnerId { get; init; }
    public Guid? ApproverId { get; init; }
    public DateOnly? DueDate { get; init; }
    public string? ContainmentAction { get; init; }
    public string? RootCause { get; init; }
    public string? CorrectiveActionPlan { get; init; }
    public string? VerificationNotes { get; init; }
}

public static class CarFields
{
    public const string Title = "title";
    public const string Description = "description";
    public const string Source = "source";
    public const string Severity = "severity";
    public const string Plant = "plant";
    public const string Line = "line";
    public const string PartNumber = "partNumber";
    public const string OwnerId = "ownerId";
    public const string ApproverId = "approverId";
    public const string DueDate = "dueDate";
    public const string ContainmentAction = "containmentAction";
    public const string RootCause = "rootCause";
    public const string CorrectiveActionPlan = "correctiveActionPlan";
    public const string VerificationNotes = "verificationNotes";

    public const int TitleMax = 200;
    public const int LongTextMax = 4000;
    public const int ShortTextMax = 100;
    public const int CommentMax = 2000;

    public static IReadOnlyList<string> DraftFields { get; } =
        [Title, Description, Source, Severity, Plant, Line, PartNumber, OwnerId, ApproverId, DueDate];
}

/// <summary>
/// FR-04: editable fields can only be changed in the status where they are relevant, and only by the
/// people responsible for that step.
/// </summary>
public static class CarFieldPolicy
{
    /// <summary>Fields that can be edited in a status by someone (ignoring who).</summary>
    public static IReadOnlySet<string> EditableInStatus(CarStatus status) => status switch
    {
        CarStatus.Draft => new HashSet<string>(CarFields.DraftFields),
        CarStatus.Containment => new HashSet<string> { CarFields.ContainmentAction },
        CarStatus.RootCauseAnalysis => new HashSet<string> { CarFields.RootCause },
        CarStatus.CorrectiveAction => new HashSet<string> { CarFields.CorrectiveActionPlan },
        CarStatus.Verification => new HashSet<string> { CarFields.VerificationNotes },
        _ => new HashSet<string>(),
    };

    /// <summary>Fields this actor may edit on this CAR right now.</summary>
    public static IReadOnlySet<string> EditableBy(CorrectiveActionRequest car, Actor actor)
    {
        var allowed = car.Status switch
        {
            CarStatus.Draft => CarWorkflow.IsActorAllowed(ActorRule.Creator, car, actor),
            CarStatus.Containment or CarStatus.RootCauseAnalysis or CarStatus.CorrectiveAction =>
                CarWorkflow.IsActorAllowed(ActorRule.AssignedOwner, car, actor),
            CarStatus.Verification => CarWorkflow.IsActorAllowed(ActorRule.Approver, car, actor),
            _ => false,
        };
        return allowed ? EditableInStatus(car.Status) : new HashSet<string>();
    }
}
