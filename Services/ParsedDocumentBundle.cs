namespace Cerebro.Services;

public sealed class ParsedDocumentBundle
{
    public const string MultimodalPrefix = "[CEREBRO_MULTIMODAL_V1]";

    public string CombinedText { get; set; } = string.Empty;
    public List<string> ImageBase64Uris { get; set; } = new();
    public string PrimaryContentType { get; set; } = "text/plain";
    public string DisplayFileName { get; set; } = string.Empty;
    public int TotalSizeKB { get; set; }
}
