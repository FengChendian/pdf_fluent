namespace pdf_fluent.Models;

public sealed class RecentDocument
{
    public const int CurrentScrollLayoutVersion = 2;

    public string FilePath { get; set; } = string.Empty;
    public int PageCount { get; set; }
    public DateTimeOffset LastOpened { get; set; }
    public double ScrollOffsetX { get; set; }
    public double ScrollOffsetY { get; set; }
    // Version 0 used 72 DIP of top padding; version 1 uses 24 DIP.
    // Version 2 also changes the page layout scale from 1.25 to 1.
    public int ScrollLayoutVersion { get; set; }
    // Preferred over the legacy layout offsets when present.
    public PdfReadingPosition? ReadingPosition { get; set; }
    public bool IsUnread { get; set; }
    public byte[]? Thumbnail { get; set; }
}
