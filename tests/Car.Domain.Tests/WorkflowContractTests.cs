using Car.Domain.Cars;
using Car.Domain.Common;
using static Car.Domain.Tests.TestCars;

namespace Car.Domain.Tests;

/// <summary>Workflow contract tests derived from requirements section 3 (T1–T8) and FR-10/FR-12.</summary>
public class WorkflowContractTests
{
    /// <summary>The transition table exactly as written in the requirements.</summary>
    private static readonly HashSet<(CarStatus From, CarStatus To)> Allowed =
    [
        (CarStatus.Draft, CarStatus.Open),                          // T1
        (CarStatus.Open, CarStatus.Containment),                    // T2
        (CarStatus.Containment, CarStatus.RootCauseAnalysis),       // T3
        (CarStatus.RootCauseAnalysis, CarStatus.CorrectiveAction),  // T4
        (CarStatus.CorrectiveAction, CarStatus.Verification),       // T5
        (CarStatus.Verification, CarStatus.Closed),                 // T6
        (CarStatus.Verification, CarStatus.CorrectiveAction),       // T7
        (CarStatus.Draft, CarStatus.Cancelled),                     // T8 ...
        (CarStatus.Open, CarStatus.Cancelled),
        (CarStatus.Containment, CarStatus.Cancelled),
        (CarStatus.RootCauseAnalysis, CarStatus.Cancelled),
        (CarStatus.CorrectiveAction, CarStatus.Cancelled),
        (CarStatus.Verification, CarStatus.Cancelled),
    ];

    public static TheoryData<CarStatus, CarStatus> ForbiddenPairs()
    {
        var data = new TheoryData<CarStatus, CarStatus>();
        foreach (var from in Enum.GetValues<CarStatus>())
        foreach (var to in Enum.GetValues<CarStatus>())
        {
            if (!Allowed.Contains((from, to))) data.Add(from, to);
        }
        return data;
    }

    [Fact]
    public void FR10_State_machine_table_matches_the_requirements_exactly()
    {
        var table = CarWorkflow.Rules.SelectMany(r => r.From.Select(f => (f, r.To))).ToHashSet();
        Assert.True(Allowed.SetEquals(table));
    }

    [Theory]
    [MemberData(nameof(ForbiddenPairs))]
    public void FR10_Any_transition_not_in_the_table_is_rejected_even_for_an_approver(CarStatus from, CarStatus to)
    {
        var car = InStatus(from);
        // Approver has every role; give the comment and fill fields so only the table can refuse it.
        var result = car.Transition(to, "comment", Approver, Now, Today);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.IllegalTransition, result.Error!.Code);
        Assert.Equal(from, car.Status);
    }

    [Theory]
    [InlineData(CarStatus.Closed)]
    [InlineData(CarStatus.Cancelled)]
    public void Closed_and_Cancelled_are_final(CarStatus final)
    {
        var car = InStatus(final);
        foreach (var to in Enum.GetValues<CarStatus>())
        {
            Assert.Equal(ErrorCodes.IllegalTransition, car.Transition(to, "x", Approver, Now, Today).Error?.Code);
        }
    }

    [Fact]
    public void Happy_path_Draft_to_Closed_by_three_roles_records_ClosedAt()
    {
        var car = InStatus(CarStatus.Closed);
        Assert.Equal(CarStatus.Closed, car.Status);
        Assert.Equal(Now, car.ClosedAt);
    }

    // ---------------------------------------------------------------- T1

    [Fact]
    public void T1_Only_the_creating_initiator_can_open()
    {
        var car = NewDraft();
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.Transition(CarStatus.Open, null, OtherInitiator, Now, Today).Error?.Code);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.Transition(CarStatus.Open, null, Approver, Now, Today).Error?.Code);
        Assert.True(car.Transition(CarStatus.Open, null, Initiator, Now, Today).IsSuccess);
    }

    [Fact]
    public void T1_Missing_owner_approver_and_due_date_are_reported_as_fields_missing()
    {
        var car = NewDraft(CompleteDraft() with { OwnerId = null, ApproverId = null, DueDate = null });
        var result = car.Transition(CarStatus.Open, null, Initiator, Now, Today);

        Assert.Equal(ErrorCodes.FieldsMissing, result.Error?.Code);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal(["approverId", "dueDate", "ownerId"], result.Error.FieldErrors!.Keys.Order());
        Assert.Equal(CarStatus.Draft, car.Status);
    }

    [Fact]
    public void T1_Due_date_today_is_accepted_boundary()
    {
        var car = NewDraft(CompleteDraft(due: Today));
        Assert.True(car.Transition(CarStatus.Open, null, Initiator, Now, Today).IsSuccess);
    }

    [Fact]
    public void T1_US02_Due_date_in_the_past_is_rejected_with_a_reason()
    {
        var car = NewDraft(CompleteDraft(due: Today.AddDays(-1)));
        var result = car.Transition(CarStatus.Open, null, Initiator, Now, Today);

        Assert.Equal(ErrorCodes.FieldsMissing, result.Error?.Code);
        Assert.Contains("today or later", result.Error!.FieldErrors!["dueDate"][0]);
    }

    // ---------------------------------------------------------------- T2–T5 (owner steps)

    [Theory]
    [InlineData(CarStatus.Open, CarStatus.Containment)]
    [InlineData(CarStatus.Containment, CarStatus.RootCauseAnalysis)]
    [InlineData(CarStatus.RootCauseAnalysis, CarStatus.CorrectiveAction)]
    [InlineData(CarStatus.CorrectiveAction, CarStatus.Verification)]
    public void US03_An_owner_who_is_not_the_assigned_owner_is_refused(CarStatus from, CarStatus to)
    {
        // This test fails if the assigned-owner check is removed.
        var car = InStatus(from);
        FillFieldFor(car, from);
        var result = car.Transition(to, null, OtherOwner, Now, Today);

        Assert.Equal(ErrorCodes.WorkflowForbidden, result.Error?.Code);
        Assert.Equal(from, car.Status);
    }

    [Theory]
    [InlineData(CarStatus.Open, CarStatus.Containment)]
    [InlineData(CarStatus.CorrectiveAction, CarStatus.Verification)]
    public void Owner_steps_are_refused_for_initiators_and_users_without_roles(CarStatus from, CarStatus to)
    {
        var car = InStatus(from);
        FillFieldFor(car, from);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.Transition(to, null, Initiator, Now, Today).Error?.Code);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.Transition(to, null, NoRole, Now, Today).Error?.Code);
    }

    [Fact]
    public void Decision0003_An_approver_may_perform_owner_steps()
    {
        var car = InStatus(CarStatus.Open);
        Assert.True(car.Transition(CarStatus.Containment, null, Approver, Now, Today).IsSuccess);
    }

    [Theory]
    [InlineData(CarStatus.Containment, CarStatus.RootCauseAnalysis, "containmentAction")]
    [InlineData(CarStatus.RootCauseAnalysis, CarStatus.CorrectiveAction, "rootCause")]
    [InlineData(CarStatus.CorrectiveAction, CarStatus.Verification, "correctiveActionPlan")]
    public void T3_T4_T5_Require_their_field(CarStatus from, CarStatus to, string field)
    {
        // InStatus(from) reaches the status without yet filling that step's field.
        var car = InStatus(from);
        var result = car.Transition(to, null, Owner, Now, Today);

        Assert.Equal(ErrorCodes.FieldsMissing, result.Error?.Code);
        Assert.True(result.Error!.FieldErrors!.ContainsKey(field));
        Assert.Equal(from, car.Status);
    }

    // ---------------------------------------------------------------- T6–T8 (approver steps)

    [Fact]
    public void T6_US04_An_owner_who_is_not_an_approver_cannot_close()
    {
        var car = InStatus(CarStatus.Verification);
        car.UpdateFields(new CarFieldUpdate { VerificationNotes = "ok" }, Approver, Now);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.Transition(CarStatus.Closed, null, Owner, Now, Today).Error?.Code);
    }

    [Fact]
    public void T6_Close_requires_verification_notes()
    {
        var car = InStatus(CarStatus.Verification);
        var result = car.Transition(CarStatus.Closed, null, Approver, Now, Today);
        Assert.True(result.Error!.FieldErrors!.ContainsKey("verificationNotes"));
    }

    [Fact]
    public void T7_FR12_Reject_requires_a_comment_and_returns_to_corrective_action()
    {
        var car = InStatus(CarStatus.Verification);
        Assert.True(car.Transition(CarStatus.CorrectiveAction, "  ", Approver, Now, Today).Error!.FieldErrors!.ContainsKey("comment"));

        var result = car.Transition(CarStatus.CorrectiveAction, "Evidence incomplete", Approver, Now, Today);
        Assert.True(result.IsSuccess);
        Assert.Equal(CarStatus.CorrectiveAction, car.Status);
        var ev = Assert.IsType<CarStatusChanged>(Assert.Single(car.DomainEvents));
        Assert.Equal("Evidence incomplete", ev.Comment);
    }

    [Fact]
    public void T7_Owner_cannot_reject()
    {
        var car = InStatus(CarStatus.Verification);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.Transition(CarStatus.CorrectiveAction, "no", Owner, Now, Today).Error?.Code);
    }

    [Theory]
    [InlineData(CarStatus.Draft)]
    [InlineData(CarStatus.Open)]
    [InlineData(CarStatus.Containment)]
    [InlineData(CarStatus.RootCauseAnalysis)]
    [InlineData(CarStatus.CorrectiveAction)]
    [InlineData(CarStatus.Verification)]
    public void T8_Approver_can_cancel_any_non_final_CAR_with_a_comment(CarStatus from)
    {
        var car = InStatus(from);
        Assert.Equal(ErrorCodes.FieldsMissing, car.Transition(CarStatus.Cancelled, null, Approver, Now, Today).Error?.Code);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.Transition(CarStatus.Cancelled, "dup", Owner, Now, Today).Error?.Code);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.Transition(CarStatus.Cancelled, "dup", Initiator, Now, Today).Error?.Code);
        Assert.True(car.Transition(CarStatus.Cancelled, "Duplicate", Approver, Now, Today).IsSuccess);
    }

    [Fact]
    public void FR11_Available_transitions_depend_on_the_user()
    {
        var car = InStatus(CarStatus.Verification);
        Assert.Empty(CarWorkflow.AvailableFor(car, Owner));
        Assert.Equal(["T6", "T7", "T8"], CarWorkflow.AvailableFor(car, Approver).Select(r => r.Id));
        Assert.Equal(["T8"], CarWorkflow.AvailableFor(NewDraft(), Approver).Select(r => r.Id)); // not the creator
        Assert.Equal(["T1"], CarWorkflow.AvailableFor(NewDraft(), Initiator).Select(r => r.Id));
    }

    [Fact]
    public void Role_inheritance_Approver_includes_Owner_includes_Initiator()
    {
        Assert.True(Approver.Has(CarRole.Owner));
        Assert.True(Approver.Has(CarRole.Initiator));
        Assert.True(Owner.Has(CarRole.Initiator));
        Assert.False(Owner.Has(CarRole.Approver));
        Assert.False(NoRole.HasAnyCarRole);
    }

    private static void FillFieldFor(CorrectiveActionRequest car, CarStatus status)
    {
        var update = status switch
        {
            CarStatus.Containment => new CarFieldUpdate { ContainmentAction = "c" },
            CarStatus.RootCauseAnalysis => new CarFieldUpdate { RootCause = "r" },
            CarStatus.CorrectiveAction => new CarFieldUpdate { CorrectiveActionPlan = "p" },
            _ => null,
        };
        if (update is not null) Assert.True(car.UpdateFields(update, Owner, Now).IsSuccess);
    }
}
