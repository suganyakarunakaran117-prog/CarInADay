using Car.Domain.Attachments;
using Car.Infrastructure.Files;

namespace Car.Application.Tests;

/// <summary>FR-51 / US-07: the server checks the file content, not just the extension.</summary>
public class FileTypeInspectorTests
{
    private readonly FileTypeInspector _inspector = new();

    private Task<bool> Check(byte[] content, FileKind kind) => _inspector.MatchesAsync(new MemoryStream(content), kind, CancellationToken.None);

    public static TheoryData<string, FileKind> ValidFiles => new()
    {
        { nameof(SampleFiles.Jpeg), FileKind.Jpeg },
        { nameof(SampleFiles.Png), FileKind.Png },
        { nameof(SampleFiles.Heic), FileKind.Heic },
        { nameof(SampleFiles.Pdf), FileKind.Pdf },
        { nameof(SampleFiles.Docx), FileKind.Docx },
        { nameof(SampleFiles.Xlsx), FileKind.Xlsx },
        { nameof(SampleFiles.Pptx), FileKind.Pptx },
        { nameof(SampleFiles.Text), FileKind.Text },
        { nameof(SampleFiles.Csv), FileKind.Csv },
    };

    private static byte[] Sample(string name) => (byte[])typeof(SampleFiles).GetProperty(name)!.GetValue(null)!;

    [Theory]
    [MemberData(nameof(ValidFiles))]
    public async Task Accepts_genuine_files_of_each_allowed_type(string sample, FileKind kind) =>
        Assert.True(await Check(Sample(sample), kind));

    [Theory]
    [InlineData(FileKind.Pdf)]
    [InlineData(FileKind.Jpeg)]
    [InlineData(FileKind.Png)]
    [InlineData(FileKind.Docx)]
    [InlineData(FileKind.Text)]
    [InlineData(FileKind.Csv)]
    public async Task US07_Renamed_executable_is_rejected_whatever_the_extension(FileKind claimed) =>
        Assert.False(await Check(SampleFiles.Exe, claimed));

    [Fact]
    public async Task Pdf_renamed_to_png_is_rejected() => Assert.False(await Check(SampleFiles.Pdf, FileKind.Png));

    [Fact]
    public async Task Xlsx_renamed_to_docx_is_rejected() => Assert.False(await Check(SampleFiles.Xlsx, FileKind.Docx));

    [Fact]
    public async Task Plain_zip_renamed_to_docx_is_rejected() => Assert.False(await Check(SampleFiles.PlainZip, FileKind.Docx));

    [Fact]
    public async Task Macro_enabled_office_content_is_rejected() => Assert.False(await Check(SampleFiles.MacroDocx, FileKind.Docx));

    [Fact]
    public async Task Text_with_binary_bytes_is_rejected() => Assert.False(await Check([.. "abc"u8, 0x00, .. "def"u8], FileKind.Text));

    [Fact]
    public async Task Text_with_invalid_utf8_is_rejected() => Assert.False(await Check([0x41, 0xC3, 0x28, 0x41], FileKind.Csv));

    [Fact]
    public async Task Empty_file_is_not_a_pdf() => Assert.False(await Check([], FileKind.Pdf));
}
