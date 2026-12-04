using System.Text;

namespace Car.Domain.Attachments;

public enum FileKind
{
    Jpeg,
    Png,
    Heic,
    Pdf,
    Docx,
    Xlsx,
    Pptx,
    Text,
    Csv,
}

public sealed record AllowedFileType(FileKind Kind, string ContentType);

/// <summary>Attachment limits and allow-list (FR-50, FR-51).</summary>
public static class AttachmentRules
{
    public const long MaxFileBytes = 25L * 1024 * 1024;

    /// <summary>Counting rule (decision 0004): only active (not soft-deleted) attachments count towards the limit.</summary>
    public const int MaxActivePerCar = 20;

    public const int MaxFileNameLength = 255;

    public static IReadOnlyDictionary<string, AllowedFileType> AllowedExtensions { get; } =
        new Dictionary<string, AllowedFileType>(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = new(FileKind.Jpeg, "image/jpeg"),
            [".jpeg"] = new(FileKind.Jpeg, "image/jpeg"),
            [".png"] = new(FileKind.Png, "image/png"),
            [".heic"] = new(FileKind.Heic, "image/heic"),
            [".pdf"] = new(FileKind.Pdf, "application/pdf"),
            [".docx"] = new(FileKind.Docx, "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
            [".xlsx"] = new(FileKind.Xlsx, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
            [".pptx"] = new(FileKind.Pptx, "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
            [".txt"] = new(FileKind.Text, "text/plain"),
            [".csv"] = new(FileKind.Csv, "text/csv"),
        };

    public static bool TryGetAllowedType(string? fileName, out AllowedFileType type)
    {
        type = default!;
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        var ext = Path.GetExtension(fileName);
        return !string.IsNullOrEmpty(ext) && AllowedExtensions.TryGetValue(ext, out type!);
    }

    /// <summary>
    /// Cleans the user's file name for display only. It is never used as a storage path.
    /// Strips directories, control and reserved characters, and limits the length.
    /// </summary>
    public static string SanitizeFileName(string? raw)
    {
        var name = (raw ?? string.Empty).Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];

        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (char.IsControl(ch) || ch is '<' or '>' or ':' or '"' or '|' or '?' or '*') continue;
            sb.Append(ch);
        }

        var cleaned = sb.ToString().Trim().Trim('.');
        if (cleaned.Length == 0) cleaned = "file";

        if (cleaned.Length > MaxFileNameLength)
        {
            var ext = Path.GetExtension(cleaned);
            cleaned = cleaned[..(MaxFileNameLength - ext.Length)] + ext;
        }
        return cleaned;
    }
}
