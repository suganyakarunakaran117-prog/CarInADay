using Car.Infrastructure.Files;
using Microsoft.Extensions.Options;

namespace Car.Application.Tests;

public sealed class LocalFileAttachmentStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "car-store-tests", Guid.NewGuid().ToString("N"));
    private readonly LocalFileAttachmentStore _store;

    public LocalFileAttachmentStoreTests() =>
        _store = new LocalFileAttachmentStore(Options.Create(new AttachmentStorageOptions { RootPath = _root }), Path.GetTempPath());

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Oversized_stream_is_rejected_and_nothing_is_kept()
    {
        var staged = await _store.StageAsync(new MemoryStream(new byte[1001]), maxBytes: 1000, CancellationToken.None);
        Assert.True(staged.ExceededLimit);
        Assert.Empty(Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Exactly_the_limit_is_accepted_boundary()
    {
        var staged = await _store.StageAsync(new MemoryStream(new byte[1000]), maxBytes: 1000, CancellationToken.None);
        Assert.False(staged.ExceededLimit);
        Assert.Equal(1000, staged.SizeBytes);
        await _store.DiscardAsync(staged);
    }

    [Fact]
    public async Task Commit_stores_under_guid_name_and_round_trips_with_sha256()
    {
        var bytes = "%PDF-1.7 synthetic"u8.ToArray();
        var staged = await _store.StageAsync(new MemoryStream(bytes), 1000, CancellationToken.None);
        var name = $"{Guid.NewGuid():N}/{Guid.NewGuid():N}";
        await _store.CommitAsync(staged, name, CancellationToken.None);

        await using var read = await _store.OpenReadAsync(name, CancellationToken.None);
        using var ms = new MemoryStream();
        await read.CopyToAsync(ms);
        Assert.Equal(bytes, ms.ToArray());
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), staged.Sha256);
    }

    [Theory]
    [InlineData("../../windows/system32")]
    [InlineData("report.pdf")]
    [InlineData("0123456789abcdef0123456789abcdef/../../x")]
    public async Task Stored_names_that_are_not_guid_paths_are_refused(string name) =>
        await Assert.ThrowsAsync<ArgumentException>(() => _store.OpenReadAsync(name, CancellationToken.None));
}
