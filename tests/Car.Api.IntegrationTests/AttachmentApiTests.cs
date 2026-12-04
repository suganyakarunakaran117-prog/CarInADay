using System.Net;
using System.Net.Http.Headers;
using Car.Api.IntegrationTests.Infrastructure;
using Car.Application.Cars;
using Car.Domain.Cars;
using Microsoft.EntityFrameworkCore;

namespace Car.Api.IntegrationTests;

/// <summary>US-07 and FR-50, FR-51, FR-53 to FR-56 against the real local file store.</summary>
[Collection(ApiCollection.Name)]
public sealed class AttachmentApiTests(CarApiFactory f)
{
    private readonly ApiSteps _steps = new(f);
    private const int MB = 1024 * 1024;

    private static byte[] Png(int size)
    {
        var bytes = new byte[size];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(bytes, 0);
        Random.Shared.NextBytes(bytes.AsSpan(sig.Length));
        return bytes;
    }

    private static Task<HttpResponseMessage> Upload(HttpClient client, Guid carId, string fileName, byte[] content)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream"); // the client's claim is ignored
        form.Add(file, "file", fileName);
        return client.PostAsync($"/api/cars/{carId}/attachments", form);
    }

    private Task<int> RowsFor(Guid carId) => f.WithDbAsync(db => db.Attachments.CountAsync(a => a.CarId == carId));

    private int StoredFilesFor(Guid carId)
    {
        var dir = Path.Combine(f.AttachmentRoot, carId.ToString("N"));
        return Directory.Exists(dir) ? Directory.GetFiles(dir).Length : 0;
    }

    [Fact]
    public async Task US07_Upload_5MB_photo_list_and_download_through_the_api()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        var initiator = await f.As(ApiSteps.Initiator);
        var content = Png(5 * MB);

        var upload = await Upload(initiator, car.Id, "weld-photo.png", content);
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var dto = await f.ReadAsync<AttachmentDto>(upload);
        Assert.Equal(("weld-photo.png", "image/png", (long)content.Length), (dto.FileName, dto.ContentType, dto.SizeBytes));
        Assert.Equal(f.Users[ApiSteps.Initiator], dto.UploadedBy!.Id);

        var list = await f.ReadAsync<List<AttachmentDto>>(await initiator.GetAsync($"/api/cars/{car.Id}/attachments"));
        Assert.Contains(list, a => a.Id == dto.Id);

        // Any CAR role can download, through the API only.
        var download = await (await f.As("owner-c@acme.test")).GetAsync($"/api/attachments/{dto.Id}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(content, await download.Content.ReadAsByteArrayAsync());
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("image/png", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());

        // Stored under a GUID name, never the user's file name.
        var stored = Assert.Single(Directory.GetFiles(Path.Combine(f.AttachmentRoot, car.Id.ToString("N"))));
        Assert.Equal(dto.Id.ToString("N"), Path.GetFileName(stored));
    }

    [Fact]
    public async Task US07_30MB_file_is_rejected_413_and_nothing_is_stored()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        var response = await Upload(await f.As(ApiSteps.Initiator), car.Id, "big.png", Png(30 * MB));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Contains("file.too-large", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, await RowsFor(car.Id));
        Assert.Equal(0, StoredFilesFor(car.Id));
    }

    [Fact]
    public async Task Boundary_exactly_25MB_is_accepted()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        var response = await Upload(await f.As(ApiSteps.Initiator), car.Id, "limit.png", Png(25 * MB));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("tool.exe")]
    [InlineData("tool.pdf")]   // renamed executable
    [InlineData("notes.txt")]  // binary content in a text file
    public async Task US07_Executable_or_renamed_file_is_rejected_415_and_nothing_is_stored(string fileName)
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        byte[] exe = [.. "MZ"u8, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF];
        var response = await Upload(await f.As(ApiSteps.Initiator), car.Id, fileName, exe);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Contains("file.type-not-allowed", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, await RowsFor(car.Id));
        Assert.Equal(0, StoredFilesFor(car.Id));
        Assert.Empty(Directory.GetFiles(Path.Combine(f.AttachmentRoot, "_staging")));
    }

    [Fact]
    public async Task US07_User_without_a_CAR_role_cannot_download_by_url()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        var dto = await f.ReadAsync<AttachmentDto>(await Upload(await f.As(ApiSteps.Initiator), car.Id, "a.png", Png(1024)));

        Assert.Equal(HttpStatusCode.Forbidden, (await (await f.As("norole@acme.test")).GetAsync($"/api/attachments/{dto.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Anonymous().GetAsync($"/api/attachments/{dto.Id}")).StatusCode);
    }

    [Fact]
    public async Task Users_not_involved_in_the_CAR_cannot_upload()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        var response = await Upload(await f.As("initiator-b@acme.test"), car.Id, "a.png", Png(1024));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task US07_FR55_FR56_Remove_hides_the_attachment_keeps_the_file_and_is_audited()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Containment);
        var owner = await f.As(ApiSteps.Owner);
        var dto = await f.ReadAsync<AttachmentDto>(await Upload(owner, car.Id, "work-instruction.pdf", "%PDF-1.7 synthetic"u8.ToArray()));

        Assert.Equal(HttpStatusCode.Forbidden, (await (await f.As(ApiSteps.Initiator)).DeleteAsync($"/api/attachments/{dto.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/attachments/{dto.Id}")).StatusCode);

        Assert.DoesNotContain(await f.ReadAsync<List<AttachmentDto>>(await owner.GetAsync($"/api/cars/{car.Id}/attachments")), a => a.Id == dto.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/attachments/{dto.Id}")).StatusCode);
        Assert.Equal(1, StoredFilesFor(car.Id)); // kept for audit

        var history = await f.ReadAsync<List<HistoryEntryDto>>(await owner.GetAsync($"/api/cars/{car.Id}/history"));
        Assert.Contains(history, h => h is { Action: "AttachmentAdded", NewValue: "work-instruction.pdf" });
        var removed = Assert.Single(history, h => h.Action == "AttachmentRemoved");
        Assert.Equal(f.Users[ApiSteps.Owner], removed.User!.Id);
    }

    [Fact]
    public async Task FR55_Attachments_of_a_closed_CAR_are_read_only()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Closed);
        var response = await Upload(await f.As(ApiSteps.Approver), car.Id, "late.png", Png(1024));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("car.read-only", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task FR50_Twenty_first_active_attachment_is_rejected()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        var initiator = await f.As(ApiSteps.Initiator);
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await Upload(initiator, car.Id, $"p{i}.png", Png(256))).StatusCode);
        }
        var response = await Upload(initiator, car.Id, "p21.png", Png(256));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("file.limit-reached", await response.Content.ReadAsStringAsync());
        Assert.Equal(20, StoredFilesFor(car.Id));
    }
}
