using Cerebro.Services;
using Microsoft.AspNetCore.Http;
using Moq;
using Xunit;

namespace Cerebro.Tests;

public class DocumentParserTests
{
    private readonly DocumentParserService _parser = new();

    [Fact]
    public async Task ParseFiles_NullOrEmptyList_ReturnsError()
    {
        // Act
        var (isValid, content, contentType, combinedName, sizeKb, error) = await _parser.ParseFilesAsync(null);

        // Assert
        Assert.False(isValid);
        Assert.Contains("select at least one file", error);
    }

    [Fact]
    public async Task ParseFiles_InvalidExtension_RejectsFile()
    {
        // Arrange
        var fileMock = new Mock<IFormFile>();
        fileMock.Setup(f => f.FileName).Returns("malicious_script.exe");
        fileMock.Setup(f => f.Length).Returns(1024);

        var filesList = new List<IFormFile> { fileMock.Object };

        // Act
        var (isValid, content, contentType, combinedName, sizeKb, error) = await _parser.ParseFilesAsync(filesList);

        // Assert
        Assert.False(isValid);
        Assert.Contains("Unsupported file type", error);
    }

    [Fact]
    public void ParsePastedText_TooShort_ReturnsError()
    {
        // Act
        var (isValid, content, error) = _parser.ParsePastedText("short text");

        // Assert
        Assert.False(isValid);
        Assert.Contains("at least 20 characters", error);
    }
}