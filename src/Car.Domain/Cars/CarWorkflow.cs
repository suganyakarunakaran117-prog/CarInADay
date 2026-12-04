using Car.Domain.Common;

namespace Car.Domain.Cars;

/// <summary>Who may perform a transition (requirements section 3).</summary>
public enum ActorRule
{
    /// <summary>Car.Initiator who created the CAR.</summary>
    Creator,

    /// <summary>The assigned owner (Car.Owner), or any Car.Approver (US-03, decision 0003).</summary>
    AssignedOwner,

    /// <summary>Any Car.Approver.</summary>
    Approver,
}

public sealed record RequiredField(string Name, string Label, Func<CorrectiveActionRequest, bool> IsPresent);

public sealed record TransitionRule(
    string Id,
    IReadOnlySet<CarStatus> From,
    CarStatus To,
    ActorRule Who,
    IReadOnlyList<RequiredField> RequiredFields,
    bool CommentRequired,
    string Label);

/// <summary>
/// Table-driven state machine: the single source of truth for allowed transitions, who can perform them
/// and which fields must be filled in. The API and UI both read from it.
/// </summary>
public static class CarWorkflow
{
    private static RequiredField Text(string name, string label, Func<CorrectiveActionRequest, string?> get) =>
        new(name, label, car => !string.IsNullOrWhiteSpace(get(car)));

    private static readonly RequiredField Title = Text("title", "Title", c => c.Title);
    private static readonly RequiredField Description = Text("description", "Description", c => c.Description);
    private static readonly RequiredField Source = new("source", "Source", c => c.Source.HasValue);
    private static readonly RequiredField SeverityField = new("severity", "Severity", c => c.Severity.HasValue);
    private static readonly RequiredField Plant = Text("plant", "Plant", c => c.Plant);
    private static readonly RequiredField Owner = new("ownerId", "Owner", c => c.OwnerId.HasValue);
    private static readonly RequiredField ApproverField = new("approverId", "Approver", c => c.ApproverId.HasValue);
    private static readonly RequiredField DueDate = new("dueDate", "Due date", c => c.DueDate.HasValue);
    private static readonly RequiredField Containment = Text("containmentAction", "Containment action", c => c.ContainmentAction);
    private static readonly RequiredField RootCause = Text("rootCause", "Root cause", c => c.RootCause);
    private static readonly RequiredField Plan = Text("correctiveActionPlan", "Corrective action plan", c => c.CorrectiveActionPlan);
    private static readonly RequiredField Verification = Text("verificationNotes", "Verification notes", c => c.VerificationNotes);

    private static IReadOnlySet<CarStatus> From(params CarStatus[] statuses) => new HashSet<CarStatus>(statuses);

    public static IReadOnlyList<TransitionRule> Rules { get; } =
    [
        new("T1", From(CarStatus.Draft), CarStatus.Open, ActorRule.Creator,
            [Title, Description, Source, SeverityField, Plant, Owner, ApproverField, DueDate], false, "Open CAR"),
        new("T2", From(CarStatus.Open), CarStatus.Containment, ActorRule.AssignedOwner, [], false, "Start containment"),
        new("T3", From(CarStatus.Containment), CarStatus.RootCauseAnalysis, ActorRule.AssignedOwner, [Containment], false, "Move to root cause analysis"),
        new("T4", From(CarStatus.RootCauseAnalysis), CarStatus.CorrectiveAction, ActorRule.AssignedOwner, [RootCause], false, "Move to corrective action"),
        new("T5", From(CarStatus.CorrectiveAction), CarStatus.Verification, ActorRule.AssignedOwner, [Plan], false, "Send to verification"),
        new("T6", From(CarStatus.Verification), CarStatus.Closed, ActorRule.Approver, [Verification], false, "Close CAR"),
        new("T7", From(CarStatus.Verification), CarStatus.CorrectiveAction, ActorRule.Approver, [], true, "Reject (send back)"),
        new("T8", From(Enum.GetValues<CarStatus>().Where(s => !s.IsFinal()).ToArray()), CarStatus.Cancelled, ActorRule.Approver, [], true, "Cancel CAR"),
    ];

    public static TransitionRule? Find(CarStatus from, CarStatus to) =>
        Rules.FirstOrDefault(r => r.From.Contains(from) && r.To == to);

    public static bool IsActorAllowed(ActorRule rule, CorrectiveActionRequest car, Actor actor) => rule switch
    {
        ActorRule.Creator => actor.Has(CarRole.Initiator) && car.InitiatorId == actor.UserId,
        ActorRule.AssignedOwner => actor.Has(CarRole.Approver)
                                   || (actor.Has(CarRole.Owner) && car.OwnerId == actor.UserId),
        ActorRule.Approver => actor.Has(CarRole.Approver),
        _ => false, // fail closed
    };

    /// <summary>
    /// Decides whether <paramref name="actor"/> may move <paramref name="car"/> to <paramref name="to"/>.
    /// Order: illegal transition (422) → wrong role/owner (403) → missing fields (400).
    /// </summary>
    public static Result<TransitionRule> Evaluate(CorrectiveActionRequest car, CarStatus to, Actor actor, string? comment, DateOnly plantToday)
    {
        var rule = Find(car.Status, to);
        if (rule is null)
        {
            return new Error(ErrorCodes.IllegalTransition,
                $"A CAR cannot move from {car.Status} to {to}.", ErrorKind.IllegalTransition);
        }

        if (!IsActorAllowed(rule.Who, car, actor))
        {
            return Error.Forbidden(rule.Who switch
            {
                ActorRule.Creator => "Only the initiator who created this CAR can open it.",
                ActorRule.AssignedOwner => "Only the assigned owner (or an approver) can perform this step.",
                _ => "Only an approver can perform this step.",
            });
        }

        var missing = MissingFields(rule, car, comment);
        if (rule.Id == "T1" && car.DueDate is { } due && due < plantToday)
        {
            missing["dueDate"] = ["Due date must be today or later."];
        }

        if (missing.Count > 0)
        {
            return Error.Validation(missing);
        }

        return rule;
    }

    public static Dictionary<string, string[]> MissingFields(TransitionRule rule, CorrectiveActionRequest car, string? comment)
    {
        var missing = new Dictionary<string, string[]>();
        foreach (var field in rule.RequiredFields.Where(f => !f.IsPresent(car)))
        {
            missing[field.Name] = [$"{field.Label} is required"];
        }
        if (rule.CommentRequired && string.IsNullOrWhiteSpace(comment))
        {
            missing["comment"] = ["A comment is required"];
        }
        return missing;
    }

    /// <summary>Transitions the actor may attempt from the CAR's current status (used to drive the UI).</summary>
    public static IReadOnlyList<TransitionRule> AvailableFor(CorrectiveActionRequest car, Actor actor) =>
        Rules.Where(r => r.From.Contains(car.Status) && IsActorAllowed(r.Who, car, actor)).ToList();
}
