using System.Text.Json;
using pdf_fluent.Models;
using pdf_fluent.Services;
using pdf_fluent.ViewModels;
using Xunit;

namespace pdf_fluent.Tests;

public sealed class DocumentPersistenceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"pdf-json-{Guid.NewGuid():N}");

    [Fact]
    public void SavingUnopenedHistoryKeepsItsLegacyScaleUntilThePositionIsUpdated()
    {
        using var recent = new RecentDocumentViewModel(new RecentDocument
        {
            FilePath = "saved.pdf",
            ScrollLayoutVersion = 1,
            ScrollOffsetY = 1165.5,
        });
        RecentDocument unopened = recent.ToModel();
        Assert.Equal(1, unopened.ScrollLayoutVersion);
        Assert.Equal(1165.5, unopened.ScrollOffsetY);

        recent.UpdateScrollOffset(new Avalonia.Vector(0, 940.5));
        RecentDocument migrated = recent.ToModel();
        Assert.Equal(2, migrated.ScrollLayoutVersion);
        Assert.Equal(940.5, migrated.ScrollOffsetY);
    }

    [Fact]
    public void MissingFavoriteThumbnailRemainsNullSoItCanReuseRecentThumbnail()
    {
        string path = Path.Combine(_directory, "favorites.json");
        var service = new FavoriteDocumentsService(path);
        service.Save([new RecentDocument { FilePath = "document.pdf" }]);
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(JsonValueKind.Null, json.RootElement[0].GetProperty("Thumbnail").ValueKind);
        Assert.Null(Assert.Single(service.Load()).Thumbnail);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DocumentHistoryPreservesThumbnailsAndReadingPositions(bool favorites)
    {
        string path = Path.Combine(_directory, "documents.json");
        byte[] thumbnail = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        var document = new RecentDocument
        {
            FilePath = @"C:\含空格 documents\阅读.pdf",
            PageCount = 311,
            LastOpened = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.FromHours(8)),
            ScrollOffsetX = 1.25,
            ScrollOffsetY = 512.5,
            ScrollLayoutVersion = 1,
            IsUnread = true,
            ReadingPosition = new PdfReadingPosition
            {
                PageNumber = 7, PageX = 143.125, PageY = 289.75, Zoom = 5,
                ViewportAnchorX = 0.5, ViewportAnchorY = 0.1,
            },
            Thumbnail = thumbnail,
        };

        if (favorites) new FavoriteDocumentsService(path).Save([document]);
        else new RecentDocumentsService(path).Save([document]);

        // The on-disk schema must remain compatible with older releases.
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(Convert.ToBase64String(thumbnail), json.RootElement[0].GetProperty("Thumbnail").GetString());
        var loaded = Assert.Single(favorites
            ? new FavoriteDocumentsService(path).Load()
            : new RecentDocumentsService(path).Load());
        Assert.Equal(document.FilePath, loaded.FilePath);
        Assert.Equal(document.PageCount, loaded.PageCount);
        Assert.Equal(document.LastOpened, loaded.LastOpened);
        Assert.Equal(document.ScrollOffsetX, loaded.ScrollOffsetX);
        Assert.Equal(document.ScrollOffsetY, loaded.ScrollOffsetY);
        Assert.Equal(document.ScrollLayoutVersion, loaded.ScrollLayoutVersion);
        Assert.Equal(document.ReadingPosition, loaded.ReadingPosition);
        Assert.Equal(document.IsUnread, loaded.IsUnread);
        Assert.Equal(thumbnail, loaded.Thumbnail);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
