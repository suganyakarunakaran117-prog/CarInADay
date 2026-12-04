using System.IO.Compression;
using System.Text;

namespace Car.Application.Tests;

/// <summary>Synthetic file contents with real signatures (no real plant documents).</summary>
public static class SampleFiles
{
    public static byte[] Jpeg => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. "JFIF"u8, 0x00, 0x01, 0x02];
    public static byte[] Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8];
    public static byte[] Heic => [0, 0, 0, 24, .. "ftyp"u8, .. "heic"u8, 0, 0, 0, 0, .. "mif1"u8];
    public static byte[] Pdf => "%PDF-1.7\n%synthetic\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();
    public static byte[] Exe => [.. "MZ"u8, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00];
    public static byte[] Text => Encoding.UTF8.GetBytes("Synthetic work instruction — Acme Rockets\r\nStep 1: check gas flow.\n");
    public static byte[] Csv => Encoding.UTF8.GetBytes("Lot,Result\nAR-1042,Pass\n");

    public static byte[] Docx => Office("word/document.xml");
    public static byte[] Xlsx => Office("xl/workbook.xml");
    public static byte[] Pptx => Office("ppt/presentation.xml");
    public static byte[] MacroDocx => Office("word/document.xml", "word/vbaProject.bin");
    public static byte[] PlainZip => Zip(["readme.txt"]);

    private static byte[] Office(params string[] parts) => Zip(["[Content_Types].xml", .. parts]);

    private static byte[] Zip(string[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in entries)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write("<x/>");
            }
        }
        return ms.ToArray();
    }
}
