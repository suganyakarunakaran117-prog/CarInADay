using System.Net;
using System.Net.Http.Json;
using Car.Application.Cars;
using Car.Domain.Cars;

namespace Car.Api.IntegrationTests.Infrastructure;

/// <summary>Reusable API steps with synthetic Acme Rockets data.</summary>
public sealed class ApiSteps(CarApiFactory f)
{
    public const string Initiator = "initiator-a@acme.test";
    public const string Owner = "owner-a@acme.test";
    public const string Approver = "approver-a@acme.test";

    public async Task<CarDetailDto> CreateDraftAsync(HttpClient client, string? title = null, string severity = "High", DateOnly? due = null)
    {
        var response = await client.PostAsJsonAsync("/api/cars", new
        {
            title = title ?? $"Weld porosity on frame batch AR-1042 ({Guid.NewGuid():N})",
            description = "Synthetic: porosity found on sample welds.",
            source = "ProductionNonconformance",
            severity,
            plant = "Acme Rockets - Plant 1",
            line = "Fabrication A",
            partNumber = "AR-1042",
            ownerId = f.Users[Owner],
            approverId = f.Users[Approver],
            dueDate = (due ?? DateOnly.FromDateTime(CarApiFactory.StartTime.UtcDateTime).AddDays(14)).ToString("yyyy-MM-dd"),
        }, CarApiFactory.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await f.ReadAsync<CarDetailDto>(response);
    }

    public async Task<CarDetailDto> GetAsync(HttpClient client, Guid id) =>
        await f.ReadAsync<CarDetailDto>(await client.GetAsync($"/api/cars/{id}"));

    public Task<HttpResponseMessage> TransitionAsync(HttpClient client, CarDetailDto car, CarStatus to, string? comment = null) =>
        client.PostAsJsonAsync($"/api/cars/{car.Id}/transitions", new { toStatus = to.ToString(), comment, rowVersion = car.RowVersion }, CarApiFactory.Json);

    public async Task<CarDetailDto> TransitionOkAsync(HttpClient client, CarDetailDto car, CarStatus to, string? comment = null)
    {
        var response = await TransitionAsync(client, car, to, comment);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await f.ReadAsync<CarDetailDto>(response);
    }

    public async Task<CarDetailDto> UpdateOkAsync(HttpClient client, CarDetailDto car, object fields)
    {
        var body = System.Text.Json.JsonSerializer.SerializeToNode(fields, CarApiFactory.Json)!.AsObject();
        body["rowVersion"] = car.RowVersion;
        var response = await client.PutAsJsonAsync($"/api/cars/{car.Id}", body, CarApiFactory.Json);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await f.ReadAsync<CarDetailDto>(response);
    }

    /// <summary>Takes a new CAR through the real API to <paramref name="target"/> using the three roles.</summary>
    public async Task<CarDetailDto> NewCarInAsync(CarStatus target, string severity = "High", DateOnly? due = null)
    {
        var initiator = await f.As(Initiator);
        var owner = await f.As(Owner);
        var approver = await f.As(Approver);

        var car = await CreateDraftAsync(initiator, severity: severity, due: due);
        if (target == CarStatus.Draft) return car;
        if (target == CarStatus.Cancelled) return await TransitionOkAsync(approver, car, CarStatus.Cancelled, "Synthetic duplicate");

        car = await TransitionOkAsync(initiator, car, CarStatus.Open);
        if (target == CarStatus.Open) return car;
        car = await TransitionOkAsync(owner, car, CarStatus.Containment);
        if (target == CarStatus.Containment) return car;
        car = await UpdateOkAsync(owner, car, new { containmentAction = "Quarantine 120 frames" });
        car = await TransitionOkAsync(owner, car, CarStatus.RootCauseAnalysis);
        if (target == CarStatus.RootCauseAnalysis) return car;
        car = await UpdateOkAsync(owner, car, new { rootCause = "Shielding gas flow too low" });
        car = await TransitionOkAsync(owner, car, CarStatus.CorrectiveAction);
        if (target == CarStatus.CorrectiveAction) return car;
        car = await UpdateOkAsync(owner, car, new { correctiveActionPlan = "Add gas-flow check to the setup sheet" });
        car = await TransitionOkAsync(owner, car, CarStatus.Verification);
        if (target == CarStatus.Verification) return car;
        car = await UpdateOkAsync(approver, car, new { verificationNotes = "Three lots passed" });
        return await TransitionOkAsync(approver, car, CarStatus.Closed);
    }
}
