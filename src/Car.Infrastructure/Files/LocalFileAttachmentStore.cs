using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Car.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace Car.Infrastructure.Files;

public sealed class AttachmentStorageOptions
{
    public const string SectionName = "AttachmentStorage";

    /// <summary>
    /// Private folder outside the web root. Must be on an encrypted volume (e.g. BitLocker); see README.
    /// Relative paths resolve against the app's content root.
    /// </summary>
    public string RootPath { get; set; } = ".car-data/attachments";
}

/// <summary>
/// Private local file store. Files are named by GUID only (<c>{carId:N}/{attachmentId:N}</c>); the user's
/// file name is never part of a path, and every path is checked to stay inside the root.
/// </summary>
public sealed partial class LocalFileAttachmentStore : IAttachmentStore
{
    private const int BufferSize = 81920;
    private readonly string _root;
    private readonly string _staging;

    public LocalFileAttachmentStore(IOptions<AttachmentStorageOptions> options, string contentRoot)
    {
        _root = Path.GetFullPath(Path.Combine(contentRoot, options.Value.RootPath));
        _staging = Path.Combine(_root, "_staging");
        Directory.CreateDirectory(_staging);
    }

    [GeneratedRegex("^[0-9a-f]{32}/[0-9a-f]{32}$")]
    private static partial Regex StoredNamePattern();

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex TokenPattern();

    public async Task<StagedFile> StageAsync(Stream content, long maxBytes, CancellationToken ct)
    {
        var token = Guid.NewGuid().ToString("N");
        var path = StagingPath(token);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferSize];
        long total = 0;
        var exceeded = false;

        await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
        {
            int read;
            while ((read = await content.ReadAsync(buffer, ct)) > 0)
            {
                total += read;
                if (total > maxBytes)
                {
                    exceeded = true;
                    break;
                }
                hash.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
            }
        }

        if (exceeded)
        {
            File.Delete(path);
            return new StagedFile(token, total, string.Empty, ExceededLimit: true);
        }
        return new StagedFile(token, total, Convert.ToHexStringLower(hash.GetHashAndReset()), ExceededLimit: false);
    }

    public Stream OpenStaged(StagedFile staged) =>
        new FileStream(StagingPath(staged.Token), FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);

    public Task CommitAsync(StagedFile staged, string storedName, CancellationToken ct)
    {
        var target = StoredPath(storedName);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(StagingPath(staged.Token), target, overwrite: false);
        return Task.CompletedTask;
    }

    public Task DiscardAsync(StagedFile staged)
    {
        var path = StagingPath(staged.Token);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    public Task<Stream> OpenReadAsync(string storedName, CancellationToken ct) =>
        Task.FromResult<Stream>(new FileStream(StoredPath(storedName), FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true));

    public Task DeleteCommittedAsync(string storedName)
    {
        var path = StoredPath(storedName);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    public Task<bool> IsReadyAsync(CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(_staging);
            var probe = Path.Combine(_staging, $"health-{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(probe, [1]);
            File.Delete(probe);
            return Task.FromResult(true);
        }
        catch (IOException)
        {
            return Task.FromResult(false);
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult(false);
        }
    }

    private string StagingPath(string token)
    {
        if (!TokenPattern().IsMatch(token)) throw new ArgumentException("Invalid staging token.", nameof(token));
        return Contained(Path.Combine(_staging, token + ".upload"));
    }

    private string StoredPath(string storedName)
    {
        if (!StoredNamePattern().IsMatch(storedName)) throw new ArgumentException("Invalid stored name.", nameof(storedName));
        var parts = storedName.Split('/');
        return Contained(Path.Combine(_root, parts[0], parts[1]));
    }

    /// <summary>Defence in depth against path traversal.</summary>
    private string Contained(string path)
    {
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Resolved path escapes the attachment root.");
        }
        return full;
    }
}
