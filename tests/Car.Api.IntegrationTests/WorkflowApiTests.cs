using System.Net;
using System.Net.Http.Json;
using Car.Api.IntegrationTests.Infrastructure;
using Car.Application.Cars;
using Car.Domain.Cars;

namespace Car.Api.IntegrationTests;

/// <summary>US-01 to US-06 and FR-01..FR-05, FR-10..FR-12, FR-20..FR-22 through the real API and database.</summary>
[Collection(ApiCollection.Name)]
public sealed class WorkflowApiTests(CarApiFactory f)
{
    private readonly ApiSteps _steps = new(f);

    [Fact]
    public async Task US01_to_US04_Draft_to_Closed_by_three_roles_with_reject_and_full_history()
    {
        var initiator = await f.As(ApiSteps.Initiator);
        var owner = await f.As(ApiSteps.Owner);
        var approver = await f.As(ApiSteps.Approver);

        var car = await _steps.NewCarInAsync(CarStatus.Verification);
        car = await _steps.TransitionOkAsync(approver, car, CarStatus.CorrectiveAction, "Work instruction not attached");
        Assert.Equal(CarStatus.CorrectiveAction, car.Status);
        car = await _steps.UpdateOkAsync(owner, car, new { correctiveActionPlan = "Updated plan with work instruction rev B" });
        car = await _steps.TransitionOkAsync(owner, car, CarStatus.Verification);
        car = await _steps.UpdateOkAsync(approver, car, new { verificationNotes = "Three lots passed" });
        car = await _steps.TransitionOkAsync(approver, car, CarStatus.Closed);

        Assert.Equal(CarStatus.Closed, car.Status);
        Assert.NotNull(car.ClosedAt);
        Assert.Empty(car.Permissions.Transitions); // final

        var history = await f.ReadAsync<List<HistoryEntryDto>>(await initiator.GetAsync($"/api/cars/{car.Id}/history"));
        var transitions = history.Where(h => h.Action == "StatusChanged").Select(h => (h.FromStatus, h.ToStatus)).Reverse().ToList();
        Assert.Equal(
        [
            (CarStatus.Draft, CarStatus.Open), (CarStatus.Open, CarStatus.Containment),
            (CarStatus.Containment, CarStatus.RootCauseAnalysis), (CarStatus.RootCauseAnalysis, CarStatus.CorrectiveAction),
            (CarStatus.CorrectiveAction, CarStatus.Verification), (CarStatus.Verification, CarStatus.CorrectiveAction),
            (CarStatus.CorrectiveAction, CarStatus.Verification), (CarStatus.Verification, CarStatus.Closed),
        ], transitions);
        Assert.All(history, h => Assert.NotNull(h.User));
        Assert.Equal(history.OrderByDescending(h => h.Timestamp).ThenByDescending(h => h.Id).Select(h => h.Id), history.Select(h => h.Id)); // FR-22 newest first
        Assert.Contains(history, h => h.Comment == "Work instruction not attached");
        Assert.Contains(history, h => h is { Action: "FieldChanged", Field: "rootCause", NewValue: "Shielding gas flow too low" });
    }

    [Fact]
    public async Task US01_Missing_required_field_is_reported_and_nothing_is_saved()
    {
        var client = await f.As(ApiSteps.Initiator);
        var before = await f.WithDbAsync(db => Task.FromResult(db.Cars.Count()));
        var response = await client.PostAsJsonAsync("/api/cars", new { title = "Only a title" }, CarApiFactory.Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("workflow.fields-missing", body);
        Assert.Contains("description", body);
        Assert.Equal(before, await f.WithDbAsync(db => Task.FromResult(db.Cars.Count())));
    }

    [Fact]
    public async Task US02_Opening_with_a_past_due_date_is_rejected_and_due_today_is_accepted()
    {
        var initiator = await f.As(ApiSteps.Initiator);
        var today = DateOnly.FromDateTime(f.Time.GetUtcNow().UtcDateTime);

        var past = await _steps.CreateDraftAsync(initiator, due: today.AddDays(-1));
        var rejected = await _steps.TransitionAsync(initiator, past, CarStatus.Open);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("today or later", await rejected.Content.ReadAsStringAsync());

        var dueToday = await _steps.CreateDraftAsync(initiator, due: today);
        Assert.Equal(CarStatus.Open, (await _steps.TransitionOkAsync(initiator, dueToday, CarStatus.Open)).Status);
    }

    [Fact]
    public async Task US03_Owner_who_is_not_assigned_gets_403_and_nothing_changes()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        var otherOwner = await f.As("owner-b@acme.test");

        var response = await _steps.TransitionAsync(otherOwner, car, CarStatus.Containment);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("workflow.forbidden", await response.Content.ReadAsStringAsync());
        Assert.Equal(CarStatus.Open, (await _steps.GetAsync(otherOwner, car.Id)).Status);
    }

    [Fact]
    public async Task US04_Owner_who_is_not_an_approver_cannot_close()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Verification);
        var response = await _steps.TransitionAsync(await f.As(ApiSteps.Owner), car, CarStatus.Closed);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Illegal_transition_returns_422_and_missing_field_returns_400()
    {
        var owner = await f.As(ApiSteps.Owner);
        var car = await _steps.NewCarInAsync(CarStatus.Containment);

        var skip = await _steps.TransitionAsync(owner, car, CarStatus.Verification);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, skip.StatusCode);
        Assert.Contains("workflow.illegal-transition", await skip.Content.ReadAsStringAsync());

        var missing = await _steps.TransitionAsync(owner, car, CarStatus.RootCauseAnalysis);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("containmentAction", await missing.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task FR12_Cancel_requires_a_comment_and_cancelled_is_final()
    {
        var approver = await f.As(ApiSteps.Approver);
        var car = await _steps.NewCarInAsync(CarStatus.RootCauseAnalysis);
        Assert.Equal(HttpStatusCode.BadRequest, (await _steps.TransitionAsync(approver, car, CarStatus.Cancelled)).StatusCode);

        car = await _steps.TransitionOkAsync(approver, car, CarStatus.Cancelled, "Duplicate of a separately tracked CAR");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _steps.TransitionAsync(approver, car, CarStatus.Open)).StatusCode);
    }

    [Fact]
    public async Task FR05_Concurrent_edit_second_save_gets_409_reload_and_nothing_is_overwritten()
    {
        var initiator = await f.As(ApiSteps.Initiator);
        var draft = await _steps.CreateDraftAsync(initiator);

        var first = await _steps.UpdateOkAsync(initiator, draft, new { title = "First editor's title" });
        var stale = await initiator.PutAsJsonAsync($"/api/cars/{draft.Id}", new { rowVersion = draft.RowVersion, title = "Second editor's title" }, CarApiFactory.Json);

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var body = await stale.Content.ReadAsStringAsync();
        Assert.Contains("car.concurrency", body);
        Assert.Contains("Reload", body);
        Assert.Equal("First editor's title", (await _steps.GetAsync(initiator, draft.Id)).Title);
        Assert.NotEqual(draft.RowVersion, first.RowVersion);
    }

    [Fact]
    public async Task FR04_Field_cannot_be_edited_outside_its_status()
    {
        var owner = await f.As(ApiSteps.Owner);
        var car = await _steps.NewCarInAsync(CarStatus.Containment);
        var response = await owner.PutAsJsonAsync($"/api/cars/{car.Id}", new { rowVersion = car.RowVersion, rootCause = "too early" }, CarApiFactory.Json);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("car.field-locked", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task FR03_Approver_reassigns_owner_only_to_a_user_with_the_owner_role()
    {
        var approver = await f.As(ApiSteps.Approver);
        var car = await _steps.NewCarInAsync(CarStatus.Containment);

        var bad = await approver.PostAsJsonAsync($"/api/cars/{car.Id}/reassign", new { newOwnerId = f.Users["initiator-b@acme.test"], rowVersion = car.RowVersion }, CarApiFactory.Json);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var byOwner = await (await f.As(ApiSteps.Owner)).PostAsJsonAsync($"/api/cars/{car.Id}/reassign", new { newOwnerId = f.Users["owner-b@acme.test"], rowVersion = car.RowVersion }, CarApiFactory.Json);
        Assert.Equal(HttpStatusCode.Forbidden, byOwner.StatusCode);

        var ok = await approver.PostAsJsonAsync($"/api/cars/{car.Id}/reassign", new { newOwnerId = f.Users["owner-b@acme.test"], rowVersion = car.RowVersion }, CarApiFactory.Json);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(f.Users["owner-b@acme.test"], (await f.ReadAsync<CarDetailDto>(ok)).Owner!.Id);
    }

    [Fact]
    public async Task FR11_Detail_only_offers_the_actions_this_user_may_take()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Verification);
        var asOwner = await _steps.GetAsync(await f.As(ApiSteps.Owner), car.Id);
        var asApprover = await _steps.GetAsync(await f.As(ApiSteps.Approver), car.Id);

        Assert.Empty(asOwner.Permissions.Transitions);
        Assert.Equal(["T6", "T7", "T8"], asApprover.Permissions.Transitions.Select(t => t.Id));
        Assert.Contains("verificationNotes", asApprover.Permissions.Transitions.Single(t => t.Id == "T6").MissingFields);
    }

    [Fact]
    public async Task Car_numbers_continue_after_the_seed_and_are_unique_under_concurrency()
    {
        var client = await f.As(ApiSteps.Initiator);
        var created = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _steps.CreateDraftAsync(client)));
        var numbers = created.Select(c => c.Number).ToList();

        Assert.Equal(numbers.Count, numbers.Distinct().Count());
        Assert.All(numbers, n => Assert.True(int.Parse(n[^4..]) > 20, n));
        Assert.All(numbers, n => Assert.Matches(@"^CAR-\d{4}-\d{4,}$", n));
    }

    [Fact]
    public async Task Idempotency_key_returns_the_same_CAR_instead_of_a_duplicate()
    {
        var client = await f.As(ApiSteps.Initiator);
        var key = Guid.NewGuid().ToString();
        var body = new { title = "Idempotent synthetic CAR", description = "d", source = "InternalAudit", severity = "Low", plant = "Acme Rockets - Plant 2" };

        async Task<CarDetailDto> Post()
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/cars") { Content = JsonContent.Create(body, options: CarApiFactory.Json) };
            req.Headers.Add("Idempotency-Key", key);
            return await f.ReadAsync<CarDetailDto>(await client.SendAsync(req));
        }

        var a = await Post();
        var b = await Post();
        Assert.Equal(a.Id, b.Id);
    }

    [Fact]
    public async Task FR30_FR31_US05_Dashboard_counts_match_the_list_filters()
    {
        var client = await f.As(ApiSteps.Approver);
        var dashboard = await f.ReadAsync<Car.Application.Dashboard.DashboardDto>(await client.GetAsync("/api/dashboard"));
        var overdueList = await f.ReadAsync<PagedResult<CarListItemDto>>(await client.GetAsync("/api/cars?overdue=true&pageSize=100"));
        var verification = await f.ReadAsync<PagedResult<CarListItemDto>>(await client.GetAsync("/api/cars?status=Verification&pageSize=1"));

        Assert.Equal(dashboard.Overdue, overdueList.TotalCount);
        Assert.All(overdueList.Items, c => Assert.True(c.IsOverdue));
        Assert.Equal(dashboard.ByStatus["Verification"], verification.TotalCount);
        Assert.Single(verification.Items); // paging
        Assert.Equal(dashboard.Total, dashboard.ByStatus.Values.Sum());
    }
}
