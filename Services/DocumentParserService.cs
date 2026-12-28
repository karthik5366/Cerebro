using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;

namespace Cerebro.Services;

public interface IDocumentParserService
{
    Task<(bool IsValid, ParsedDocumentBundle Bundle, string ErrorMessage)> ParseFilesAsync(IList<IFormFile>? files);
    (bool IsValid, ParsedDocumentBundle Bundle, string ErrorMessage) ParsePastedText(string? rawText);
}

public sealed class DocumentParserService : IDocumentParserService
{
    private const long MaxTotalFileSize = 10 * 1024 * 1024; // 10 MB aggregate limit
    private const int MaxFileCount = 5;
    private const int MaxDocxEntries = 500;
    private const long MaxDocxUncompressedBytes = 25 * 1024 * 1024; // 25 MB zip-bomb limit
    private const int MaxXmlChars = 5_000_000;
    private const int MaxPdfPages = 200;
    private const int MaxExtractedTextChars = 500_000;

    private static readonly string[] AllowedTextExts = { ".txt", ".pdf", ".docx" };
    private static readonly string[] AllowedImageExts = { ".png", ".jpg", ".jpeg", ".webp", ".gif" };

    public async Task<(bool IsValid, ParsedDocumentBundle Bundle, string ErrorMessage)> ParseFilesAsync(IList<IFormFile>? files)
    {
        var bundle = new ParsedDocumentBundle();

        if (files == null || files.Count == 0)
            return (false, bundle, "Please select at least one file to upload.");

        if (files.Count > MaxFileCount)
            return (false, bundle, $"You can upload a maximum of {MaxFileCount} files per study session.");

        long totalBytes = files.Sum(f => f.Length);
        if (totalBytes > MaxTotalFileSize)
            return (false, bundle, "Combined file size exceeds the 10 MB limit.");

        var textBuilder = new StringBuilder();
        var fileNames = new List<string>();

        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var safeFileName = SanitizeFileName(file.FileName);
            var ext = Path.GetExtension(safeFileName).ToLowerInvariant();

            if (!AllowedTextExts.Contains(ext) && !AllowedImageExts.Contains(ext))
                return (false, bundle, $"Unsupported file type for '{safeFileName}'. Allowed: .txt, .pdf, .docx, .png, .jpg, .jpeg, .webp, .gif");

            fileNames.Add(safeFileName);

            try
            {
                string fileContent = string.Empty;

                if (ext == ".txt")
                {
                    using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    fileContent = await ReadBoundedTextAsync(reader, MaxExtractedTextChars);
                }
                else if (ext == ".pdf")
                {
                    using var ms = new MemoryStream((int)Math.Min(file.Length, MaxTotalFileSize));
                    await file.CopyToAsync(ms);
                    var bytes = GetBufferSlice(ms);

                    if (!HasPdfMagicBytes(bytes))
                        return (false, bundle, $"File '{safeFileName}' is not a valid PDF document.");

                    using var pdfStream = new MemoryStream(ms.GetBuffer(), 0, (int)ms.Length, writable: false);
                    using var pdf = PdfDocument.Open(pdfStream);
                    if (pdf.NumberOfPages > MaxPdfPages)
                        return (false, bundle, $"PDF '{safeFileName}' exceeds the maximum allowed limit of {MaxPdfPages} pages.");

                    var sb = new StringBuilder();
                    foreach (var page in pdf.GetPages())
                    {
                        var pageText = page.Text ?? string.Empty;
                        if (sb.Length + pageText.Length > MaxExtractedTextChars)
                        {
                            sb.Append(pageText.AsSpan(0, Math.Max(0, MaxExtractedTextChars - sb.Length)));
                            break;
                        }
                        sb.AppendLine(pageText);
                    }
                    fileContent = sb.ToString();
                }
                else if (ext == ".docx")
                {
                    using var ms = new MemoryStream((int)Math.Min(file.Length, MaxTotalFileSize));
                    await file.CopyToAsync(ms);
                    var bytes = GetBufferSlice(ms);

                    if (!HasZipMagicBytes(bytes))
                        return (false, bundle, $"File '{safeFileName}' is not a valid DOCX archive.");

                    ms.Position = 0;
                    var (docxValid, docxText, docxErr) = ExtractDocxSafely(ms, safeFileName);
                    if (!docxValid)
                        return (false, bundle, docxErr);

                    fileContent = docxText;
                }
                else if (AllowedImageExts.Contains(ext))
                {
                    using var ms = new MemoryStream((int)Math.Min(file.Length, MaxTotalFileSize));
                    await file.CopyToAsync(ms);
                    var bytes = GetBufferSlice(ms);

                    if (!HasValidImageMagicBytes(ext, bytes))
                        return (false, bundle, $"File '{safeFileName}' does not match a valid {ext} image signature.");

                    var mime = ext switch
                    {
                        ".png" => "image/png",
                        ".webp" => "image/webp",
                        ".gif" => "image/gif",
                        _ => "image/jpeg"
                    };

                    var base64 = Convert.ToBase64String(ms.GetBuffer(), 0, (int)ms.Length);
                    bundle.ImageBase64Uris.Add($"data:{mime};base64,{base64}");
                }

                if (!string.IsNullOrWhiteSpace(fileContent) && textBuilder.Length < MaxExtractedTextChars)
                {
                    textBuilder.AppendLine();
                    textBuilder.AppendLine($"=== ATTACHED FILE #{i + 1}: {safeFileName} ===");
                    var trimmed = fileContent.Trim();
                    if (textBuilder.Length + trimmed.Length > MaxExtractedTextChars)
                    {
                        textBuilder.Append(trimmed.AsSpan(0, Math.Max(0, MaxExtractedTextChars - textBuilder.Length)));
                    }
                    else
                    {
                        textBuilder.AppendLine(trimmed);
                    }
                }
            }
            catch (XmlException)
            {
                return (false, bundle, $"Failed to parse '{safeFileName}'. Document XML is invalid or exceeds safety limits.");
            }
            catch (InvalidDataException)
            {
                return (false, bundle, $"Failed to parse '{safeFileName}'. Archive is corrupt or exceeds safety limits.");
            }
            catch (Exception)
            {
                return (false, bundle, $"Failed to parse '{safeFileName}'. File may be corrupt or encrypted.");
            }
        }

        bundle.CombinedText = textBuilder.ToString().Trim();
        bundle.TotalSizeKB = ComputeSizeKB(totalBytes);
        bundle.DisplayFileName = fileNames.Count == 1 ? fileNames[0] : $"{fileNames[0]} + {fileNames.Count - 1} other files";
        bundle.PrimaryContentType = bundle.ImageBase64Uris.Count > 0 ? "multipart/vision" : "text/plain";

        if (string.IsNullOrWhiteSpace(bundle.CombinedText) && bundle.ImageBase64Uris.Count == 0)
            return (false, bundle, "No readable text or images found in uploaded files.");

        return (true, bundle, string.Empty);
    }

    public (bool IsValid, ParsedDocumentBundle Bundle, string ErrorMessage) ParsePastedText(string? rawText)
    {
        var bundle = new ParsedDocumentBundle();
        if (string.IsNullOrWhiteSpace(rawText) || rawText.Trim().Length < 20)
            return (false, bundle, "Please paste at least 20 characters of study notes.");

        var byteCount = Encoding.UTF8.GetByteCount(rawText);
        if (byteCount > MaxTotalFileSize)
            return (false, bundle, "Pasted notes exceed the 10 MB limit. Please shorten your notes or upload files instead.");

        bundle.CombinedText = rawText.Trim();
        bundle.PrimaryContentType = "text/plain";
        bundle.TotalSizeKB = ComputeSizeKB(Encoding.UTF8.GetByteCount(bundle.CombinedText));
        return (true, bundle, string.Empty);
    }

    public static string SanitizeFileName(string? rawFileName)
    {
        if (string.IsNullOrWhiteSpace(rawFileName))
            return "unnamed_file";

        // Strip directory segments from both POSIX and Windows style paths
        var normalized = rawFileName.Replace('\\', '/');
        var fileName = Path.GetFileName(normalized);
        var sb = new StringBuilder(fileName.Length);
        foreach (var ch in fileName)
        {
            if (char.IsControl(ch) || ch == '\r' || ch == '\n')
                continue;
            sb.Append(ch);
        }

        var cleaned = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "unnamed_file" : cleaned;
    }

    private static (bool IsValid, string Text, string Error) ExtractDocxSafely(Stream zipStream, string safeFileName)
    {
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);

        if (zip.Entries.Count > MaxDocxEntries)
            return (false, string.Empty, $"DOCX '{safeFileName}' contains too many archive entries (max {MaxDocxEntries}).");

        if (zip.GetEntry("[Content_Types].xml") == null)
            return (false, string.Empty, $"File '{safeFileName}' is not a valid DOCX package (missing [Content_Types].xml).");

        // Enforce aggregate uncompressed size cap by bounded streaming reads
        long totalUncompressed = 0;
        var buffer = new byte[8192];
        byte[]? documentXmlBytes = null;

        foreach (var entry in zip.Entries)
        {
            var isTarget = string.Equals(entry.FullName, "word/document.xml", StringComparison.OrdinalIgnoreCase);
            using var entryStream = entry.Open();
            using var targetMs = isTarget ? new MemoryStream() : null;

            int read;
            while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
            {
                totalUncompressed += read;
                if (totalUncompressed > MaxDocxUncompressedBytes)
                    return (false, string.Empty, $"DOCX '{safeFileName}' exceeds the maximum uncompressed size limit (25 MB).");

                targetMs?.Write(buffer, 0, read);
            }

            if (targetMs != null)
                documentXmlBytes = targetMs.ToArray();
        }

        if (documentXmlBytes == null)
            return (true, string.Empty, string.Empty);

        var xmlSettings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxXmlChars
        };

        using var docStream = new MemoryStream(documentXmlBytes, writable: false);
        using var xmlReader = XmlReader.Create(docStream, xmlSettings);
        var xDoc = XDocument.Load(xmlReader);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var texts = xDoc.Descendants(w + "t").Select(t => t.Value);
        var combined = string.Join(" ", texts);
        if (combined.Length > MaxExtractedTextChars)
            combined = combined[..MaxExtractedTextChars];

        return (true, combined, string.Empty);
    }

    private static async Task<string> ReadBoundedTextAsync(StreamReader reader, int maxChars)
    {
        var sb = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            var remaining = maxChars - sb.Length;
            if (remaining <= 0)
                break;
            sb.Append(buffer, 0, Math.Min(read, remaining));
        }
        return sb.ToString();
    }

    private static ReadOnlySpan<byte> GetBufferSlice(MemoryStream ms) =>
        new(ms.GetBuffer(), 0, (int)ms.Length);

    private static int ComputeSizeKB(long bytes) =>
        Math.Max(1, (int)Math.Ceiling(bytes / 1024.0));

    private static bool HasPdfMagicBytes(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 5
        && bytes[0] == 0x25 // %
        && bytes[1] == 0x50 // P
        && bytes[2] == 0x44 // D
        && bytes[3] == 0x46 // F
        && bytes[4] == 0x2D; // -

    private static bool HasZipMagicBytes(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 4
        && bytes[0] == 0x50 // P
        && bytes[1] == 0x4B // K
        && bytes[2] == 0x03
        && bytes[3] == 0x04;

    private static bool HasValidImageMagicBytes(string ext, ReadOnlySpan<byte> bytes) => ext switch
    {
        ".png" => bytes.Length >= 8
            && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A,
        ".jpg" or ".jpeg" => bytes.Length >= 3
            && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
        ".webp" => bytes.Length >= 12
            && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
            && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50,
        ".gif" => bytes.Length >= 6
            && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x38
            && (bytes[4] == 0x37 || bytes[4] == 0x39) && bytes[5] == 0x61,
        _ => false
    };
}
