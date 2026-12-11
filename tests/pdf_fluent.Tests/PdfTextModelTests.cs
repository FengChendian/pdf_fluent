using pdf_fluent.Models;
using pdf_fluent.Services;
using Xunit;

namespace pdf_fluent.Tests;

public sealed class PdfTextModelTests
{
    [Fact]
    public void HitTestUsesSpatialLinesInsteadOfReadingOrder()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0),
        [
            Character(0, 'B', 0, 10),
            Character(1, 'A', 0, 110),
            Character(2, 'B', 10, 110),
        ]);

        PdfTextHit hit = Assert.NotNull(page.HitTest(4, 105));
        Assert.Equal(1, hit.CharacterIndex);
        Assert.Equal(1, hit.CaretIndex);
        Assert.True(hit.IsOnText);
        Assert.Null(page.HitTest(80, 105));

        PdfTextHit nearest = Assert.NotNull(page.HitTest(80, 105, nearestOnLine: true));
        Assert.Equal(2, nearest.CharacterIndex);
        Assert.Equal(3, nearest.CaretIndex);
    }

    [Fact]
    public void HitTestSwitchesColumnsAtTheGutterMidline()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0),
        [
            Character(0, 'a', 0, 110),
            Character(1, 'b', 10, 110),
            Character(2, 'A', 0, 90),
            Character(3, 'B', 10, 90),
            Character(4, 'x', 100, 110),
            Character(5, 'y', 110, 110),
            Character(6, 'X', 100, 90),
            Character(7, 'Y', 110, 90),
        ]);

        // The left column ends at x=20 and the right column starts at x=100,
        // so the gutter midline is x=60.
        PdfTextHit left = Assert.NotNull(page.HitTest(40, 105, nearestOnLine: true));
        Assert.Equal(1, left.CharacterIndex);
        Assert.Equal(2, left.CaretIndex);
        Assert.Equal(1, Assert.NotNull(page.HitTest(59.9, 105, nearestOnLine: true)).CharacterIndex);

        PdfTextHit right = Assert.NotNull(page.HitTest(60.1, 105, nearestOnLine: true));
        Assert.Equal(4, right.CharacterIndex);
        Assert.Equal(4, right.CaretIndex);

        // At the exact midline the left column wins: only past the midline
        // may the caret enter the right column.
        Assert.Equal(2, Assert.NotNull(page.HitTest(60, 105, nearestOnLine: true)).CaretIndex);
        Assert.Null(page.HitTest(40, 105));
    }

    [Fact]
    public void HitTestKeepsShortLastLineInTheLeftColumn()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 240, 240, 0),
        [
            Character(0, 'S', 0, 150),
            Character(1, 'R', 100, 150),
            Character(2, 'a', 0, 130),
            Character(3, 'b', 10, 130),
            Character(4, 'c', 20, 130),
            Character(5, 'd', 30, 130),
            Character(6, 'e', 40, 130),
            Character(7, 'X', 100, 130),
            Character(8, 'a', 0, 110),
            Character(9, 'b', 10, 110),
            Character(10, 'c', 20, 110),
            Character(11, 'd', 30, 110),
            Character(12, 'e', 40, 110),
            Character(13, 'X', 100, 110),
        ]);

        // The short line's own gap is [10,100] (midline 55), but the gutter
        // shared with the surrounding lines is [50,100] (midline 75). A
        // pointer at x=70 is past the short line's local midpoint yet still
        // on the left side of the real gutter, so it must stay in the left
        // column instead of snapping to the right column.
        PdfTextHit left = Assert.NotNull(page.HitTest(70, 145, nearestOnLine: true));
        Assert.Equal(0, left.CharacterIndex);
        Assert.Equal(1, left.CaretIndex);

        PdfTextHit right = Assert.NotNull(page.HitTest(80, 145, nearestOnLine: true));
        Assert.Equal(1, right.CharacterIndex);
        Assert.Equal(1, right.CaretIndex);
    }

    [Fact]
    public void HitTestIgnoresLeadingSpaceWhenLocatingTheGutter()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 240, 240, 0),
        [
            Character(0, 'L', 0, 150),
            new PdfTextCharacter(
                1,
                ' ',
                new PdfRect(100, 150, 120, 140),
                new PdfRect(100, 151, 120, 139)),
            Character(2, 'R', 120, 150),
            Character(3, 'a', 0, 130),
            Character(4, 'b', 10, 130),
            Character(5, 'c', 20, 130),
            Character(6, 'd', 30, 130),
            Character(7, 'e', 40, 130),
            Character(8, 'R', 120, 130),
            Character(9, 'a', 0, 110),
            Character(10, 'b', 10, 110),
            Character(11, 'c', 20, 110),
            Character(12, 'd', 30, 110),
            Character(13, 'e', 40, 110),
            Character(14, 'R', 120, 110),
        ]);

        // Visible glyphs leave [10,120] empty on the short line and [50,120]
        // on the longer lines, giving a real midline of x=85. The invisible
        // leading space at 100..120 must not pull the caret into the right
        // column at x=80.
        PdfTextHit left = Assert.NotNull(page.HitTest(80, 145, nearestOnLine: true));
        Assert.Equal(0, left.CharacterIndex);
        Assert.Equal(1, left.CaretIndex);

        PdfTextHit right = Assert.NotNull(page.HitTest(90, 145, nearestOnLine: true));
        Assert.Equal(2, right.CharacterIndex);
        Assert.Equal(2, right.CaretIndex);
    }

    [Fact]
    public void HitTestOnlyEntersStaggeredRightColumnPastTheMidline()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 240, 200, 0),
        [
            Character(0, 'A', 0, 190),
            Character(1, 'B', 0, 150),
            Character(2, 'R', 100, 190),
            Character(3, 'S', 100, 170),
            Character(4, 'T', 100, 150),
        ]);

        // At y=165 there is only a right-column line. Left of the gutter
        // midline no left-column line contains the pointer, so the selection
        // endpoint must stay where it is rather than jump to the right.
        Assert.Null(page.HitTest(40, 165, nearestOnLine: true));

        PdfTextHit right = Assert.NotNull(page.HitTest(96, 165, nearestOnLine: true));
        Assert.Equal(3, right.CharacterIndex);
        Assert.Equal(3, right.CaretIndex);
    }

    [Fact]
    public void HitTestAllowsTextInsideColumnGutter()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 240, 200, 0),
        [
            Character(0, 'A', 0, 190),
            Character(1, 'B', 0, 150),
            Character(2, 'M', 50, 170),
            Character(3, 'R', 100, 190),
            Character(4, 'S', 100, 150),
        ]);

        PdfTextHit hit = Assert.NotNull(page.HitTest(54, 165, nearestOnLine: true));
        Assert.Equal(2, hit.CharacterIndex);
        Assert.True(hit.IsOnText);
    }

    [Fact]
    public void UnicodeOffsetsMapBackToPdfiumCharacterIndices()
    {
        PdfTextPage page = CreatePage("A😀B");

        Assert.Equal("A😀B", page.Text);
        Assert.Equal("😀B", page.GetText(1, 2));
        PdfSearchResult result = Assert.Single(PdfTextSearch.SearchPage(page, "😀b"));
        Assert.Equal(1, result.CharacterIndex);
        Assert.Equal(2, result.CharacterCount);
        Assert.Equal("A😀B", result.Context);
        Assert.Single(page.GetMergedRects(0, 3));
    }

    [Fact]
    public void GeometryMergesLinesAndClipsCharactersToCropBox()
    {
        var page = new PdfTextPage(0, new PdfRect(5, 120, 35, 0),
        [
            Character(0, 'A', 0, 110),
            Character(1, 'B', 10, 110),
            Character(2, 'C', 30, 110),
            Character(3, 'D', 0, 90),
            Character(4, 'E', 0, 50),
        ]);

        IReadOnlyList<PdfRect> rects = page.GetMergedRects(0, 4);
        Assert.Equal(2, rects.Count);
        Assert.Equal(new PdfRect(5, 110.5, 35, 99.5), rects[0]);
        Assert.Equal(new PdfRect(5, 90.5, 10, 79.5), rects[1]);
    }

    [Fact]
    public void GeometryDoesNotMergeColumnsWhenReadingOrderMovesBackwards()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 120, 200, 0),
        [
            Character(0, 'A', 100, 110),
            Character(1, 'B', 0, 110),
        ]);

        IReadOnlyList<PdfRect> rects = page.GetMergedRects(0, 2);
        Assert.Equal(2, rects.Count);
        Assert.Equal(new PdfRect(100, 110.5, 110, 99.5), rects[0]);
        Assert.Equal(new PdfRect(0, 110.5, 10, 99.5), rects[1]);
    }

    [Fact]
    public void GeometryMergesOverlappingIntervalsAfterCharacterSplitting()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 120, 200, 0),
        [
            Character(0, 'A', 0, 110),
            new PdfTextCharacter(
                1,
                ' ',
                new PdfRect(10, 110, 30, 100),
                new PdfRect(10, 111, 30, 99)),
            Character(2, 'B', 15, 110),
        ]);

        PdfRect rect = Assert.Single(page.GetMergedRects(0, 3));
        Assert.Equal(new PdfRect(0, 110.5, 30, 99.5), rect);
    }

    [Fact]
    public void SelectionHeightUsesTheWholeLineEvenBeforeTallerCharactersAreSelected()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0),
        [
            new PdfTextCharacter(0, 'a', new PdfRect(10, 107, 18, 100), new PdfRect(9, 111, 19, 98), BaselineY: 100),
            new PdfTextCharacter(1, 'b', new PdfRect(20, 110, 28, 100), new PdfRect(19, 112, 29, 98), BaselineY: 100),
            new PdfTextCharacter(2, 'g', new PdfRect(30, 107, 38, 97), new PdfRect(29, 111, 39, 96), BaselineY: 100),
            new PdfTextCharacter(3, 'L', new PdfRect(40, 114, 48, 100), new PdfRect(39, 115, 49, 97), BaselineY: 100),
        ]);

        for (int start = 0; start < page.CharacterCount; start++)
        for (int count = 1; count <= page.CharacterCount - start; count++)
        {
            PdfRect rect = Assert.Single(page.GetMergedRects(start, count));
            Assert.Equal(114.75, rect.T);
            Assert.Equal(96.25, rect.B);
            Assert.Equal(page.Characters[start].Bounds.L, rect.L);
            Assert.Equal(page.Characters[start + count - 1].Bounds.R, rect.R);
        }
    }

    [Fact]
    public void SelectionHeightIsLocalToEachLineAndColumnAndClippedToThePage()
    {
        var page = new PdfTextPage(0, new PdfRect(5, 112, 190, 90),
        [
            Character(0, 'a', 0, 110),
            new PdfTextCharacter(1, 'B', new PdfRect(10, 114, 20, 99), new PdfRect(10, 115, 20, 98)),
            new PdfTextCharacter(2, 'R', new PdfRect(150, 120, 160, 95), new PdfRect(150, 121, 160, 94)),
            new PdfTextCharacter(3, 'g', new PdfRect(10, 95, 20, 89), new PdfRect(10, 96, 20, 88)),
        ]);

        Assert.Equal(new PdfRect(5, 112, 10, 98.25), Assert.Single(page.GetMergedRects(0, 1)));
        Assert.Equal(new PdfRect(150, 112, 160, 94.25), Assert.Single(page.GetMergedRects(2, 1)));
        Assert.Equal(new PdfRect(10, 95.3, 20, 90), Assert.Single(page.GetMergedRects(3, 1)));
        Assert.Equal(3, page.GetMergedRects(0, 4).Count);
    }

    [Fact]
    public void OverlappingLooseBoxesCannotChainSeveralRowsIntoOneSelectionBlock()
    {
        var characters = new List<PdfTextCharacter>();
        for (int row = 0; row < 6; row++)
        for (int column = 0; column < 6; column++)
        {
            double x = 10 + column * 10;
            double y = 110 - row * 12;
            characters.Add(new PdfTextCharacter(characters.Count, 'a',
                new PdfRect(x, y, x + 8, y - 10),
                new PdfRect(x, y + 4, x + 8, y - 16)));
        }
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0), characters);

        foreach (PdfTextCharacter character in characters)
        {
            Assert.Equal(new PdfRect(character.Bounds.L, character.Bounds.T + 0.5,
                character.Bounds.R, character.Bounds.B - 0.5),
                Assert.Single(page.GetMergedRects(character.Index, 1)));
            Assert.Equal(character.Index, Assert.NotNull(page.HitTest(
                character.Bounds.CenterX, character.Bounds.CenterY)).CharacterIndex);
        }
        Assert.Equal(6, page.GetMergedRects(0, characters.Count).Count);
    }

    [Theory]
    [InlineData(2, 0.25)]
    [InlineData(10, 0.5)]
    [InlineData(40, 0.75)]
    public void SelectionPaddingUsesInkHeightAndIsSymmetricAndBounded(double height, double padding)
    {
        var ink = new PdfRect(10, 100 + height, 20, 100);
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0),
        [
            // Deliberately asymmetric font metrics must not move the highlight.
            new PdfTextCharacter(0, 'A', ink, new PdfRect(9, 130 + height, 21, 99), BaselineY: 100),
        ]);

        Assert.Equal(new PdfRect(10, ink.T + padding, 20, ink.B - padding),
            Assert.Single(page.GetMergedRects(0, 1)));
    }

    [Fact]
    public void WhitespaceAndMissingGlyphBoxesDoNotInflateSelectionHeight()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0),
        [
            new PdfTextCharacter(0, 'a', new PdfRect(10, 107, 18, 100), new PdfRect(9, 120, 19, 95), BaselineY: 100),
            new PdfTextCharacter(1, ' ', new PdfRect(19, 150, 24, 80), new PdfRect(19, 155, 24, 75), BaselineY: 100),
            new PdfTextCharacter(2, '\r', new PdfRect(24, 150, 25, 80), new PdfRect(24, 155, 25, 75), BaselineY: 100),
            new PdfTextCharacter(3, 'x', default, new PdfRect(25, 160, 30, 70), BaselineY: 100),
            new PdfTextCharacter(4, 'A', new PdfRect(30, 110, 38, 100), new PdfRect(29, 120, 39, 95), BaselineY: 100),
            new PdfTextCharacter(5, 'g', new PdfRect(40, 107, 48, 97), new PdfRect(39, 120, 49, 95), BaselineY: 100),
        ]);

        for (int index = 0; index < page.CharacterCount; index++)
        {
            if (index == 3) continue; // No horizontal glyph geometry to select.
            PdfRect rect = Assert.Single(page.GetMergedRects(index, 1));
            Assert.Equal(110.65, rect.T, 8);
            Assert.Equal(96.35, rect.B, 8);
        }
    }

    [Fact]
    public void SelectionFallsBackToLooseBoundsWhenTheWholeSegmentHasNoUsableInk()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0),
        [
            new PdfTextCharacter(0, ' ', new PdfRect(10, 107, 18, 100), new PdfRect(9, 112, 19, 98), BaselineY: 100),
            new PdfTextCharacter(1, 'x', default, new PdfRect(19, 114, 29, 96), BaselineY: 100),
        ]);

        Assert.Equal(new PdfRect(10, 114, 18, 96), Assert.Single(page.GetMergedRects(0, 1)));
    }

    [Theory]
    [InlineData(0.4, 0.2)]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(4, 0.5)]
    public void CloseRowsLimitBothSidesOfPaddingWithoutShrinkingTheInk(double gap, double padding)
    {
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0),
        [
            new PdfTextCharacter(0, 'A', new PdfRect(10, 110, 20, 100), new PdfRect(9, 115, 21, 95), BaselineY: 100),
            new PdfTextCharacter(1, 'g', new PdfRect(10, 100 - gap, 20, 90 - gap),
                new PdfRect(9, 105 - gap, 21, 85 - gap), BaselineY: 90 - gap),
        ]);

        PdfRect upper = Assert.Single(page.GetMergedRects(0, 1));
        PdfRect lower = Assert.Single(page.GetMergedRects(1, 1));
        Assert.Equal(110 + padding, upper.T, 8);
        Assert.Equal(100 - padding, upper.B, 8);
        Assert.Equal(100 - gap + padding, lower.T, 8);
        Assert.Equal(90 - gap - padding, lower.B, 8);
        if (gap >= 0) Assert.True(upper.B >= lower.T - 1e-8);
    }

    [Fact]
    public void PaddingUsesTheSmallerGapOnBothSidesOfTheMiddleRow()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0),
        [
            new PdfTextCharacter(0, 'A', new PdfRect(10, 121, 20, 111), new PdfRect(9, 126, 21, 106), BaselineY: 111),
            new PdfTextCharacter(1, 'B', new PdfRect(10, 110, 20, 100), new PdfRect(9, 115, 21, 95), BaselineY: 100),
            new PdfTextCharacter(2, 'g', new PdfRect(10, 99.6, 20, 89.6), new PdfRect(9, 104.6, 21, 84.6), BaselineY: 89.6),
        ]);

        PdfRect middle = Assert.Single(page.GetMergedRects(1, 1));
        Assert.Equal(110.2, middle.T, 8);
        Assert.Equal(99.8, middle.B, 8);
        Assert.True(Assert.Single(page.GetMergedRects(0, 1)).B > middle.T);
        Assert.Equal(middle.B, Assert.Single(page.GetMergedRects(2, 1)).T, 8);
    }

    [Fact]
    public void CloseRowsInAnotherColumnDoNotReduceSelectionPadding()
    {
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0),
        [
            new PdfTextCharacter(0, 'A', new PdfRect(10, 110, 20, 100), new PdfRect(9, 115, 21, 95), BaselineY: 100),
            new PdfTextCharacter(1, 'g', new PdfRect(150, 100.2, 160, 90.2),
                new PdfRect(149, 105.2, 161, 85.2), BaselineY: 90.2),
        ]);

        Assert.Equal(new PdfRect(10, 110.5, 20, 99.5), Assert.Single(page.GetMergedRects(0, 1)));
        Assert.Equal(new PdfRect(150, 100.7, 160, 89.7), Assert.Single(page.GetMergedRects(1, 1)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NeighbouringLoosePaddingCannotStealAHitOnTheGlyph(bool dragging)
    {
        var page = new PdfTextPage(0, new PdfRect(0, 200, 200, 0),
        [
            new PdfTextCharacter(0, 'a', new PdfRect(10, 110, 20, 100), new PdfRect(8, 112, 26, 98)),
            new PdfTextCharacter(1, 'i', new PdfRect(21, 110, 23, 100), new PdfRect(21, 112, 27, 98)),
        ]);

        PdfTextHit hit = Assert.NotNull(page.HitTest(22, 105, nearestOnLine: dragging));
        Assert.Equal(1, hit.CharacterIndex);
        Assert.True(hit.IsOnText);
    }

    [Fact]
    public void BackwardCrossPageRangeSelectsWholeIntermediatePages()
    {
        var range = new PdfTextRange(
            new PdfTextPosition(2, 4),
            new PdfTextPosition(0, 3)).Normalize();

        Assert.Equal((3, 7), range.GetPageRange(0, 10));
        Assert.Equal((0, 10), range.GetPageRange(1, 10));
        Assert.Equal((0, 4), range.GetPageRange(2, 10));
        Assert.Null(range.GetPageRange(3, 10));
    }

    [Fact]
    public void SearchReturnsAllMatchesWithSingleLineContext()
    {
        PdfTextPage page = CreatePage("Alpha\r\nbeta alpha gamma alpha");
        IReadOnlyList<PdfSearchResult> results = PdfTextSearch.SearchPage(page, "alpha");

        Assert.Equal(3, results.Count);
        Assert.Equal([0, 12, 24], results.Select(result => result.CharacterIndex).ToArray());
        Assert.All(results, result => Assert.DoesNotContain('\r', result.Context));
        Assert.Single(PdfTextSearch.SearchPage(page, "Alpha", matchCase: true));
    }

    [Theory]
    [InlineData('\u0002')]
    [InlineData('\u00ad')]
    public void DiscretionaryHyphensAreOmittedFromCopiedTextAndSearch(char hyphen)
    {
        PdfTextPage page = CreatePage($"sys{hyphen}tem sys-tem");

        Assert.Equal("system sys-tem", page.Text);
        Assert.Equal("sys", page.GetText(0, 4));
        Assert.Equal(string.Empty, page.GetText(3, 1));
        Assert.Equal("system", page.GetText(0, 7));
        Assert.Equal(15, page.CharacterCount);

        PdfSearchResult wholeWord = Assert.Single(PdfTextSearch.SearchPage(page, "system"));
        Assert.Equal(0, wholeWord.CharacterIndex);
        Assert.Equal(7, wholeWord.CharacterCount);
        Assert.Equal("system sys-tem", wholeWord.Context);
        PdfSearchResult suffix = Assert.Single(PdfTextSearch.SearchPage(page, "tem", matchCase: true),
            result => result.CharacterIndex < 7);
        Assert.Equal(4, suffix.CharacterIndex);
        Assert.Equal(3, suffix.CharacterCount);
        Assert.Equal("tem", page.GetText(suffix.CharacterIndex, suffix.CharacterCount));
        Assert.Equal(3, PdfTextSearch.SearchPage(page, "sys")[0].CharacterCount);
        Assert.Single(PdfTextSearch.SearchPage(page, "sys-tem"));
    }

    [Fact]
    public void TextOffsetsSkipRunsOfOmittedCharactersAndPreserveSurrogatePairs()
    {
        PdfTextPage page = CreatePage("\0\u0002A\0\u0002\u00ad😀\u0002B\0\u0002");

        Assert.Equal("A😀B", page.Text);
        Assert.Equal(2, page.CharacterIndexFromTextOffset(0));
        Assert.Equal(6, page.CharacterIndexFromTextOffset(1));
        Assert.Equal(6, page.CharacterIndexFromTextOffset(2));
        Assert.Equal(8, page.CharacterIndexFromTextOffset(3));
        Assert.Equal(page.CharacterCount, page.CharacterIndexFromTextOffset(4));
        PdfSearchResult emoji = Assert.Single(PdfTextSearch.SearchPage(page, "😀"));
        Assert.Equal(6, emoji.CharacterIndex);
        Assert.Equal(1, emoji.CharacterCount);
        PdfSearchResult letter = Assert.Single(PdfTextSearch.SearchPage(page, "A"));
        Assert.Equal(2, letter.CharacterIndex);
        Assert.Equal(1, letter.CharacterCount);
    }

    private static PdfTextPage CreatePage(string text) => new(
        0,
        new PdfRect(0, 120, 600, 0),
        text.EnumerateRunes().Select((rune, index) => new PdfTextCharacter(
            index,
            (uint)rune.Value,
            new PdfRect(index * 10, 110, index * 10 + 10, 100),
            new PdfRect(index * 10, 111, index * 10 + 10, 99))).ToArray());

    private static PdfTextCharacter Character(int index, char value, double x, double top) => new(
        index,
        value,
        new PdfRect(x, top, x + 10, top - 10),
        new PdfRect(x, top + 1, x + 10, top - 11));
}
