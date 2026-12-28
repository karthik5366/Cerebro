using System.IO.Compression;
using System.Text;
using Cerebro.Services;
using Microsoft.AspNetCore.Http;
using Moq;
using Xunit;

namespace Cerebro.Tests;

public class DocumentParserSecurityTests
{
    private readonly DocumentParserService _parser = new();

    private static IFormFile MockFile(string name, byte[] bytes)
    {
        var mock = new Mock<IFormFile>();
        mock.Setup(f => f.FileName).Returns(name);
        mock.Setup(f => f.Length).Returns(bytes.Length);
        mock.Setup(f => f.OpenReadStream()).Returns(() => new MemoryStream(bytes));
        mock.Setup(f => f.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns<Stream, CancellationToken>((stream, _) =>
            {
                stream.Write(bytes, 0, bytes.Length);
                return Task.CompletedTask;
            });
        return mock.Object;
    }

    [Fact]
    public async Task ParseFiles_SpoofedPdfMagicBytes_Rejected()
    {
        var fakePdf = MockFile("fake.pdf", Encoding.UTF8.GetBytes("NOT A REAL PDF FILE CONTENT"));
        var (valid, _, error) = await _parser.ParseFilesAsync(new List<IFormFile> { fakePdf });
        Assert.False(valid);
        Assert.Contains("valid PDF", error);
    }

    [Fact]
    public async Task ParseFiles_SpoofedPngMagicBytes_Rejected()
    {
        var fakePng = MockFile("fake.png", Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>"));
        var (valid, _, error) = await _parser.ParseFilesAsync(new List<IFormFile> { fakePng });
        Assert.False(valid);
        Assert.Contains("image signature", error);
    }

    [Fact]
    public async Task ParseFiles_SpoofedDocxWithoutContentTypes_Rejected()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("random.txt");
            using var sw = new StreamWriter(entry.Open());
            sw.Write("hello");
        }
        var fakeDocx = MockFile("fake.docx", ms.ToArray());
        var (valid, _, error) = await _parser.ParseFilesAsync(new List<IFormFile> { fakeDocx });
        Assert.False(valid);
        Assert.Contains("[Content_Types].xml", error);
    }

    [Fact]
    public async Task ParseFiles_DocxExceedingEntryCountCap_Rejected()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("[Content_Types].xml");
            for (int i = 0; i < 505; i++)
                zip.CreateEntry($"entry_{i}.xml");
        }
        var bombDocx = MockFile("many.docx", ms.ToArray());
        var (valid, _, error) = await _parser.ParseFilesAsync(new List<IFormFile> { bombDocx });
        Assert.False(valid);
        Assert.Contains("too many archive entries", error);
    }

    [Fact]
    public async Task ParseFiles_DocxExceedingUncompressedCap_Rejected()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var ct = zip.CreateEntry("[Content_Types].xml").Open())
                ct.Write(Encoding.UTF8.GetBytes("<Types/>"));

            using (var doc = zip.CreateEntry("word/document.xml", CompressionLevel.SmallestSize).Open())
            {
                var chunk = new byte[1024 * 1024]; // 1 MB of zeros compresses tiny
                for (int i = 0; i < 26; i++)
                    doc.Write(chunk, 0, chunk.Length);
            }
        }
        var bombDocx = MockFile("bomb.docx", ms.ToArray());
        var (valid, _, error) = await _parser.ParseFilesAsync(new List<IFormFile> { bombDocx });
        Assert.False(valid);
        Assert.Contains("uncompressed size limit", error);
    }

    [Fact]
    public async Task ParseFiles_ValidDocx_ExtractsText()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var ct = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
                ct.Write("<Types/>");

            using (var doc = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
                doc.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Clean study notes</w:t></w:r></w:p></w:body></w:document>");
        }
        var validDocx = MockFile("lecture.docx", ms.ToArray());
        var (valid, bundle, _) = await _parser.ParseFilesAsync(new List<IFormFile> { validDocx });
        Assert.True(valid);
        Assert.Contains("Clean study notes", bundle.CombinedText);
    }

    [Fact]
    public async Task ParseFiles_CorruptDocx_FailsGracefully()
    {
        var bytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0xFF, 0xFF, 0xFF, 0xFF };
        var corrupt = MockFile("corrupt.docx", bytes);
        var (valid, _, error) = await _parser.ParseFilesAsync(new List<IFormFile> { corrupt });
        Assert.False(valid);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public async Task ParseFiles_MoreThanFiveFiles_Rejected()
    {
        var files = Enumerable.Range(1, 6)
            .Select(i => MockFile($"n{i}.txt", Encoding.UTF8.GetBytes("study notes content")))
            .Cast<IFormFile>()
            .ToList();
        var (valid, _, error) = await _parser.ParseFilesAsync(files);
        Assert.False(valid);
        Assert.Contains("maximum of 5", error);
    }

    [Fact]
    public async Task ParseFiles_Exceeds10MbLimit_Rejected()
    {
        var mock = new Mock<IFormFile>();
        mock.Setup(f => f.FileName).Returns("huge.txt");
        mock.Setup(f => f.Length).Returns(11L * 1024 * 1024);
        var (valid, _, error) = await _parser.ParseFilesAsync(new List<IFormFile> { mock.Object });
        Assert.False(valid);
        Assert.Contains("10 MB", error);
    }

    [Fact]
    public async Task ParseFiles_PathTraversalFilename_Sanitized()
    {
        var txt = MockFile("..\\..\\evil\r\nnotes.txt", Encoding.UTF8.GetBytes("Valid content for testing sanitization."));
        var (valid, bundle, _) = await _parser.ParseFilesAsync(new List<IFormFile> { txt });
        Assert.True(valid);
        Assert.Equal("evilnotes.txt", bundle.DisplayFileName);
        Assert.DoesNotContain("..", bundle.CombinedText);
        Assert.DoesNotContain("\r", bundle.DisplayFileName);
    }

    [Fact]
    public void ParsePastedText_Exceeds10MbUtf8_Rejected()
    {
        // Multi-byte UTF-8 characters exceed 10 MB byte count while char length is < 10M
        var oversized = new string('é', 5_500_000);
        var (valid, _, error) = _parser.ParsePastedText(oversized);
        Assert.False(valid);
        Assert.Contains("10 MB", error);
    }

    [Fact]
    public void ParsePastedText_ValidText_ComputesUtf8SizeKB()
    {
        var validText = new string('a', 2048);
        var (valid, bundle, _) = _parser.ParsePastedText(validText);
        Assert.True(valid);
        Assert.Equal(2, bundle.TotalSizeKB);
    }
}
