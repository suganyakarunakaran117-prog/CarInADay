using Car.Api.Errors;
using Car.Api.Security;
using Car.Application.Attachments;
using Car.Application.Cars;
using Car.Application.Dashboard;
using Car.Application.Reminders;
using Car.Application.Abstractions;
using Car.Domain.Attachments;
using Car.Domain.Cars;
using Car.Domain.Common;
using Car.Infrastructure.Notifications;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Car.Api.Endpoints;

public static class CarEndpoints
{
    /// <summary>Every /api/* endpoint is in this group and requires a signed-in user with a CAR role.</summary>
    public static RouteGroupBuilder MapCarApi(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization(CarPolicies.CarUser);

        var cars = api.MapGroup("/cars").WithTags("Cars");

        cars.MapGet("/", async ([AsParameters] CarListParameters p, CarService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAsync(p.ToQuery(), ct)))
            .Produces<PagedResult<CarListItemDto>>()
            .WithSummary("Lists CARs with filters (status, severity, plant, owner, overdue, search), sorting and paging.");

        cars.MapPost("/", async (CreateCarRequest request, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
            HttpContext ctx, CarService svc, CancellationToken ct) =>
        {
            var result = await svc.CreateAsync(request, idempotencyKey, ctx.User.GetActor(), ct);
            return result.IsSuccess
                ? Results.Created($"/api/cars/{result.Value.Id}", result.Value)
                : result.Error!.ToProblem(ctx);
        }).Produces<CarDetailDto>(StatusCodes.Status201Created).ProducesValidationProblem()
          .WithSummary("Raises a CAR in Draft. Accepts an Idempotency-Key header.");

        cars.MapGet("/{id:guid}", async (Guid id, HttpContext ctx, CarService svc, CancellationToken ct) =>
            (await svc.GetAsync(id, ctx.User.GetActor(), ct)).ToHttp(ctx))
            .Produces<CarDetailDto>().ProducesProblem(404)
            .WithSummary("CAR detail with attachments and the actions the current user may take.");

        cars.MapPut("/{id:guid}", async (Guid id, UpdateCarRequest request, HttpContext ctx, CarService svc, CancellationToken ct) =>
            (await svc.UpdateAsync(id, request, ctx.User.GetActor(), ct)).ToHttp(ctx))
            .Produces<CarDetailDto>().ProducesProblem(400).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422)
            .WithSummary("Updates fields editable in the current status. Requires rowVersion; 409 if the CAR changed.");

        cars.MapPost("/{id:guid}/transitions", async (Guid id, TransitionRequest request, HttpContext ctx, CarService svc, CancellationToken ct) =>
            (await svc.TransitionAsync(id, request, ctx.User.GetActor(), ct)).ToHttp(ctx))
            .Produces<CarDetailDto>().ProducesProblem(400).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422)
            .WithSummary("Moves the CAR through the workflow (T1–T8). Requires rowVersion.");

        cars.MapPost("/{id:guid}/reassign", async (Guid id, ReassignOwnerRequest request, HttpContext ctx, CarService svc, CancellationToken ct) =>
            (await svc.ReassignOwnerAsync(id, request, ctx.User.GetActor(), ct)).ToHttp(ctx))
            .Produces<CarDetailDto>().ProducesProblem(400).ProducesProblem(403).ProducesProblem(409)
            .WithSummary("Approver reassigns the owner. Requires rowVersion.");

        cars.MapGet("/{id:guid}/history", async (Guid id, HttpContext ctx, CarService svc, CancellationToken ct) =>
            (await svc.GetHistoryAsync(id, ct)).ToHttp(ctx))
            .Produces<List<HistoryEntryDto>>().ProducesProblem(404)
            .WithSummary("Audit history, newest first. Read-only: there is no API to change or delete history.");

        cars.MapGet("/{id:guid}/attachments", async (Guid id, HttpContext ctx, AttachmentService svc, CancellationToken ct) =>
            (await svc.ListAsync(id, ctx.User.GetActor(), ct)).ToHttp(ctx))
            .Produces<List<AttachmentDto>>()
            .WithTags("Attachments");

        cars.MapPost("/{id:guid}/attachments", UploadAsync)
            .WithTags("Attachments")
            .WithMetadata(new RequestSizeLimitAttribute(AttachmentRules.MaxFileBytes + 1024 * 1024))
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<AttachmentDto>(StatusCodes.Status201Created)
            .ProducesProblem(403).ProducesProblem(413).ProducesProblem(415).ProducesProblem(422)
            .WithSummary("Uploads one file (multipart field 'file'), ≤ 25 MB, allow-listed type checked by extension and content.");

        var attachments = api.MapGroup("/attachments").WithTags("Attachments");

        attachments.MapGet("/{id:guid}", async (Guid id, HttpContext ctx, AttachmentService svc, CancellationToken ct) =>
        {
            var result = await svc.DownloadAsync(id, ctx.User.GetActor(), ct);
            if (result.IsFailure) return result.Error!.ToProblem(ctx);
            var file = result.Value;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.File(file.Content, file.ContentType, fileDownloadName: file.FileName);
        }).Produces(200, contentType: "application/octet-stream").ProducesProblem(404)
          .WithSummary("Authorised download, streamed with Content-Disposition: attachment and nosniff.");

        attachments.MapDelete("/{id:guid}", async (Guid id, HttpContext ctx, AttachmentService svc, CancellationToken ct) =>
            (await svc.RemoveAsync(id, ctx.User.GetActor(), ct)).ToNoContent(ctx))
            .Produces(204).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422)
            .WithSummary("Soft-deletes an attachment (uploader or approver; not on Closed/Cancelled CARs).");

        api.MapGet("/dashboard", async (string? plant, Severity? severity, DashboardService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetAsync(new DashboardQuery(plant, severity), ct)))
            .Produces<DashboardDto>()
            .WithTags("Dashboard");

        api.MapGet("/users", async (CarRole? role, CarService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListUsersAsync(role is CarRole.None ? null : role, ct)))
            .Produces<List<UserOptionDto>>()
            .WithTags("Users")
            .WithSummary("Users holding CAR roles (for owner/approver pickers).");

        if (app.Environment.IsDevelopment())
        {
            // Dev-only demo helpers (not mapped outside Development). Approvers only.
            var dev = api.MapGroup("/dev").WithTags("Dev").RequireAuthorization(p => p.RequireRole(CarRoleNames.Approver));
            dev.MapPost("/reminders/run", async (DateOnly? date, ReminderService reminders, IPlantClock clock, CancellationToken ct) =>
                Results.Ok(await reminders.RunAsync(date ?? clock.Today, ct)))
                .WithSummary("Runs the reminder pass now, optionally as of a given plant date (demo of the fake clock).");
            dev.MapPost("/outbox/dispatch", async (OutboxDispatcher dispatcher, CancellationToken ct) =>
                Results.Ok(new { processed = await dispatcher.DispatchOnceAsync(ct) }));
        }

        return api;
    }

    private static async Task<IResult> UploadAsync(Guid id, HttpContext ctx, AttachmentService svc, CancellationToken ct)
    {
        var request = ctx.Request;
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
            || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value))
        {
            return Error.Validation("file", "Send the file as multipart/form-data in a field named 'file'.").ToProblem(ctx);
        }

        // Stream the multipart body straight to the store; the file is never buffered whole in memory.
        var reader = new MultipartReader(HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value!, request.Body);
        MultipartSection? section;
        while ((section = await reader.ReadNextSectionAsync(ct)) is not null)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                || !disposition.DispositionType.Equals("form-data")
                || string.IsNullOrEmpty(disposition.FileName.Value ?? disposition.FileNameStar.Value))
            {
                continue;
            }

            var fileName = disposition.FileNameStar.Value ?? HeaderUtilities.RemoveQuotes(disposition.FileName).Value;
            var result = await svc.UploadAsync(id, fileName, section.Body, ctx.User.GetActor(), ct);
            return result.IsSuccess
                ? Results.Created($"/api/attachments/{result.Value.Id}", result.Value)
                : result.Error!.ToProblem(ctx);
        }
        return Error.Validation("file", "No file was found in the request.").ToProblem(ctx);
    }
}

public sealed class CarListParameters
{
    public CarStatus? Status { get; init; }
    public Severity? Severity { get; init; }
    public string? Plant { get; init; }
    public Guid? OwnerId { get; init; }
    public bool? Overdue { get; init; }
    public string? Search { get; init; }
    public string? Sort { get; init; }
    public int? Page { get; init; }
    public int? PageSize { get; init; }

    public CarListQuery ToQuery() => new()
    {
        Status = Status, Severity = Severity, Plant = Plant, OwnerId = OwnerId, Overdue = Overdue,
        Search = Search, Sort = Sort, Page = Page ?? 1, PageSize = PageSize ?? 20,
    };
}
