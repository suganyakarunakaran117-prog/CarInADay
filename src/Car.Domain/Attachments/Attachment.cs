namespace Car.Domain.Attachments;

/// <summary>Evidence file metadata. The stored object name is a GUID path, never the user's file name.</summary>
public sealed class Attachment
{
    private Attachment() { } // EF

    public Guid Id { get; private set; }
    public Guid CarId { get; private set; }

    /// <summary>Original file name, cleaned, display only.</summary>
    public string FileName { get; private set; } = string.Empty;

    /// <summary>Content type derived from the server-validated file kind, never from the client.</summary>
    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = string.Empty;
    public string StoredName { get; private set; } = string.Empty;
    public Guid UploadedBy { get; private set; }
    public DateTimeOffset UploadedAt { get; private set; }
    public Guid? DeletedBy { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsDeleted => DeletedAt.HasValue;

    public static Attachment Create(
        Guid id, Guid carId, string fileName, string contentType, long sizeBytes, string sha256,
        string storedName, Guid uploadedBy, DateTimeOffset uploadedAt) => new()
    {
        Id = id,
        CarId = carId,
        FileName = AttachmentRules.SanitizeFileName(fileName),
        ContentType = contentType,
        SizeBytes = sizeBytes,
        Sha256 = sha256,
        StoredName = storedName,
        UploadedBy = uploadedBy,
        UploadedAt = uploadedAt,
    };

    internal void MarkDeleted(Guid by, DateTimeOffset at)
    {
        DeletedBy = by;
        DeletedAt = at;
    }
}
