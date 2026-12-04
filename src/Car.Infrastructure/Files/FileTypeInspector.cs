using System.IO.Compression;
using System.Text;
using Car.Application.Abstractions;
using Car.Domain.Attachments;

namespace Car.Infrastructure.Files;

/// <summary>
/// Checks file content against the expected type (FR-51): magic bytes for images/PDF, container structure
/// for Office files, and strict UTF-8 text without binary bytes for TXT/CSV. A renamed executable fails.
/// </summary>
public sealed class FileTypeInspector : IFileTypeInspector
{
    private const int TextSampleBytes = 1024 * 1024;

    private static readonly HashSet<string> HeicBrands = ["heic", "heix", "hevc", "hevx", "heim", "heis", "mif1", "msf1"];

    public async Task<bool> MatchesAsync(Stream content, FileKind expected, CancellationToken ct)
    {
        var header = new byte[16];
        var n = await ReadUpToAsync(content, header, ct);
        var h = header.AsSpan(0, n);

        switch (expected)
        {
            case FileKind.Jpeg:
                return h.StartsWith((byte[])[0xFF, 0xD8, 0xFF]);
            case FileKind.Png:
                return h.StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            case FileKind.Heic:
                return n >= 12 && Encoding.ASCII.GetString(header, 4, 4) == "ftyp"
                               && HeicBrands.Contains(Encoding.ASCII.GetString(header, 8, 4));
            case FileKind.Pdf:
                return h.StartsWith("%PDF-"u8);
            case FileKind.Docx:
                return h.StartsWith((byte[])[0x50, 0x4B, 0x03, 0x04]) && IsOfficeContainer(content, "word/");
            case FileKind.Xlsx:
                return h.StartsWith((byte[])[0x50, 0x4B, 0x03, 0x04]) && IsOfficeContainer(content, "xl/");
            case FileKind.Pptx:
                return h.StartsWith((byte[])[0x50, 0x4B, 0x03, 0x04]) && IsOfficeContainer(content, "ppt/");
            case FileKind.Text:
            case FileKind.Csv:
                return await IsPlainTextAsync(content, header, n, ct);
            default:
                return false; // fail closed
        }
    }

    /// <summary>Reads only the zip directory (no decompression, so zip bombs are harmless). Macro-enabled content is rejected.</summary>
    private static bool IsOfficeContainer(Stream content, string partPrefix)
    {
        if (!content.CanSeek) return false;
        try
        {
            content.Position = 0;
            using var zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            var names = zip.Entries.Select(e => e.FullName).ToList();
            return names.Contains("[Content_Types].xml")
                   && names.Any(n => n.StartsWith(partPrefix, StringComparison.Ordinal))
                   && !names.Any(n => n.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static async Task<bool> IsPlainTextAsync(Stream content, byte[] header, int headerLength, CancellationToken ct)
    {
        // Reject well-known binary signatures outright (PE/ELF/zip/pdf etc.).
        var h = header.AsSpan(0, headerLength);
        if (h.StartsWith("MZ"u8) || h.StartsWith((byte[])[0x7F, 0x45, 0x4C, 0x46]) || h.StartsWith((byte[])[0x50, 0x4B, 0x03, 0x04]))
        {
            return false;
        }

        var sample = new byte[TextSampleBytes];
        header.AsSpan(0, headerLength).CopyTo(sample);
        var total = headerLength + await ReadUpToAsync(content, sample.AsMemory(headerLength), ct);
        var reachedEnd = total < TextSampleBytes;

        for (var i = 0; i < total; i++)
        {
            var b = sample[i];
            if (b == 0) return false;
            if (b < 0x20 && b is not (0x09 or 0x0A or 0x0C or 0x0D)) return false;
        }

        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        // If we cut the sample mid-character, allow up to 3 trailing bytes to be incomplete.
        for (var trim = 0; trim <= (reachedEnd ? 0 : 3); trim++)
        {
            try
            {
                strict.GetCharCount(sample, 0, total - trim);
                return true;
            }
            catch (DecoderFallbackException)
            {
                // try with fewer trailing bytes
            }
        }
        return false;
    }

    private static async Task<int> ReadUpToAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], ct);
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    private static Task<int> ReadUpToAsync(Stream stream, byte[] buffer, CancellationToken ct) =>
        ReadUpToAsync(stream, buffer.AsMemory(), ct);
}
