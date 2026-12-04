using Car.Domain.Cars;

namespace Car.Domain.Tests;

/// <summary>Synthetic Acme Rockets fixtures shared by domain tests.</summary>
public static class TestCars
{
    public static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = new(2026, 12, 4);

    public static readonly Guid InitiatorId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid OwnerId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid OtherOwnerId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid ApproverId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    public static readonly Guid OtherInitiatorId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    public static Actor Initiator => new(InitiatorId, CarRole.Initiator);
    public static Actor OtherInitiator => new(OtherInitiatorId, CarRole.Initiator);
    public static Actor Owner => new(OwnerId, CarRole.Owner);
    public static Actor OtherOwner => new(OtherOwnerId, CarRole.Owner);
    public static Actor Approver => new(ApproverId, CarRole.Approver);
    public static Actor NoRole => new(Guid.NewGuid(), CarRole.None);

    public static CarFieldUpdate CompleteDraft(DateOnly? due = null) => new()
    {
        Title = "Weld porosity on frame batch AR-1042",
        Description = "Synthetic: porosity found on sample welds.",
        Source = CarSource.ProductionNonconformance,
        Severity = Severity.High,
        Plant = "Acme Rockets - Plant 1",
        Line = "Fabrication A",
        PartNumber = "AR-1042",
        OwnerId = OwnerId,
        ApproverId = ApproverId,
        DueDate = due ?? Today.AddDays(14),
    };

    public static CorrectiveActionRequest NewDraft(CarFieldUpdate? data = null)
    {
        var result = CorrectiveActionRequest.Create(Guid.NewGuid(), "CAR-2026-0100", data ?? CompleteDraft(), Initiator, Now);
        Assert.True(result.IsSuccess, result.Error?.Message);
        result.Value.DequeueEvents();
        return result.Value;
    }

    /// <summary>Walks the real workflow (no shortcuts) to reach <paramref name="target"/>.</summary>
    public static CorrectiveActionRequest InStatus(CarStatus target)
    {
        var car = NewDraft();
        if (target == CarStatus.Draft) return car;

        if (target == CarStatus.Cancelled)
        {
            Ok(car.Transition(CarStatus.Cancelled, "Synthetic duplicate", Approver, Now, Today));
            return car;
        }

        CarStatus[] path = [CarStatus.Open, CarStatus.Containment, CarStatus.RootCauseAnalysis, CarStatus.CorrectiveAction, CarStatus.Verification, CarStatus.Closed];
        foreach (var next in path)
        {
            switch (next)
            {
                case CarStatus.Open: Ok(car.Transition(next, null, Initiator, Now, Today)); break;
                case CarStatus.Containment: Ok(car.Transition(next, null, Owner, Now, Today)); break;
                case CarStatus.RootCauseAnalysis:
                    Ok(car.UpdateFields(new CarFieldUpdate { ContainmentAction = "Quarantine 120 frames" }, Owner, Now));
                    Ok(car.Transition(next, null, Owner, Now, Today)); break;
                case CarStatus.CorrectiveAction:
                    Ok(car.UpdateFields(new CarFieldUpdate { RootCause = "Shielding gas flow too low" }, Owner, Now));
                    Ok(car.Transition(next, null, Owner, Now, Today)); break;
                case CarStatus.Verification:
                    Ok(car.UpdateFields(new CarFieldUpdate { CorrectiveActionPlan = "Add gas flow check to setup sheet" }, Owner, Now));
                    Ok(car.Transition(next, null, Owner, Now, Today)); break;
                case CarStatus.Closed:
                    Ok(car.UpdateFields(new CarFieldUpdate { VerificationNotes = "Three lots passed" }, Approver, Now));
                    Ok(car.Transition(next, null, Approver, Now, Today)); break;
            }
            if (next == target) break;
        }
        Assert.Equal(target, car.Status);
        car.DequeueEvents();
        return car;
    }

    private static void Ok(Common.Result r) => Assert.True(r.IsSuccess, r.Error?.Message);
}
