using System.Text;
using Cerebro.Services;
using Microsoft.AspNetCore.Http;
using Moq;
using Xunit;

namespace Cerebro.Tests;

public class MultimodalParserTests
{
    private readonly DocumentParserService _parser = new();

    private static IFormFile MockFile(string name, byte[] bytes)
    {
        var mock = new Mock<IFormFile>();
        mock.Setup(f => f.FileName).Returns(name);
        mock.Setup(f => f.Length).Returns(bytes.Length);
        mock.Setup(f => f.OpenReadStream()).Returns(new MemoryStream(bytes));
        mock.Setup(f => f.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns<Stream, CancellationToken>((stream, _) =>
            {
                stream.Write(bytes, 0, bytes.Length);
                return Task.CompletedTask;
            });
        return mock.Object;
    }

    [Fact]
    public async Task ParseFiles_TextPlusImage_PreservesBoth()
    {
        var txt = MockFile("notes.txt", Encoding.UTF8.GetBytes("Operating systems process scheduling notes."));
        var png = MockFile("diagram.png", new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        var (valid, bundle, error) = await _parser.ParseFilesAsync(new List<IFormFile> { txt, png });

        Assert.True(valid);
        Assert.Contains("notes.txt", bundle.CombinedText);
        Assert.Contains("process scheduling", bundle.CombinedText);
        Assert.Single(bundle.ImageBase64Uris);
        Assert.StartsWith("data:image/png;base64,", bundle.ImageBase64Uris[0]);
        Assert.Equal("multipart/vision", bundle.PrimaryContentType);
    }

    [Fact]
    public async Task ParseFiles_ThreeImages_AllPreserved()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var files = new List<IFormFile>
        {
            MockFile("slide1.png", png), MockFile("slide2.png", png), MockFile("slide3.png", png)
        };
        var (valid, bundle, _) = await _parser.ParseFilesAsync(files);

        Assert.True(valid);
        Assert.Equal(3, bundle.ImageBase64Uris.Count);
    }

    [Fact]
    public async Task ParseFiles_TextOnly_HasNoImages()
    {
        var txt = MockFile("notes.txt", Encoding.UTF8.GetBytes("Plain text study notes for testing."));
        var (valid, bundle, _) = await _parser.ParseFilesAsync(new List<IFormFile> { txt });

        Assert.True(valid);
        Assert.Empty(bundle.ImageBase64Uris);
        Assert.Equal("text/plain", bundle.PrimaryContentType);
    }
}
