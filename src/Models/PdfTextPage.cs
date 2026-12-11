using System.Globalization;
using System.Text;

namespace pdf_fluent.Models;

public sealed class PdfTextPage
{
    // PDF points. Chromium's PDF viewer uses the same 20pt hit-test radius
    // (FPDFText_GetCharIndexAtPos in pdf/pdfium/pdfium_page.cc), which is what
    // makes Edge pick the column on the pointer's side of a gutter.
    private const double ColumnProbeRadius = 20;

    private readonly int[] _textOffsets;
    private readonly TextLine[] _lines;
    private readonly (double Top, double Bottom, int Line)[] _selectionVerticalBounds;
    private readonly double _minColumnGapWidth;
    private readonly double _minColumnBandWidth;

    public PdfTextPage(
        int pageIndex,
        PdfRect cropBox,
        IReadOnlyList<PdfTextCharacter> characters)
    {
        PageIndex = pageIndex;
        CropBox = cropBox;
        Characters = characters as PdfTextCharacter[] ?? characters.ToArray();
        if (Characters.Select(character => character.Index).Where((index, i) => index != i).Any())
            throw new ArgumentException("字符索引必须连续且按 PDFium 阅读顺序排列。", nameof(characters));

        var text = new StringBuilder(Characters.Count);
        _textOffsets = new int[Characters.Count + 1];
        foreach (PdfTextCharacter character in Characters)
        {
            _textOffsets[character.Index] = text.Length;
            // PDFium replaces a discretionary line-end hyphen with U+0002.
            // Keep its character/geometry for selection, but omit it (and the
            // Unicode soft hyphen) from the text shared by copying and search.
            if (character.Unicode is 0 or 0x0002 or 0x00AD) continue;
            if (character.Unicode <= char.MaxValue)
                text.Append((char)character.Unicode);
            else if (character.Unicode <= 0x10FFFF)
                text.Append(char.ConvertFromUtf32((int)character.Unicode));
        }
        _textOffsets[^1] = text.Length;
        Text = text.ToString();

        double medianGlyphHeight = MeasureMedianGlyphHeight(Characters, CropBox);
        _minColumnGapWidth = Math.Max(3, medianGlyphHeight * 0.5);
        _minColumnBandWidth = Math.Max(6, medianGlyphHeight * 0.8);
        _lines = BuildLines();
        _selectionVerticalBounds = BuildSelectionVerticalBounds();
    }

    public int PageIndex { get; }
    public PdfRect CropBox { get; }
    public IReadOnlyList<PdfTextCharacter> Characters { get; }
    public int CharacterCount => Characters.Count;
    public string Text { get; }
    public bool HasText => CharacterCount > 0;

    public string GetText(int startIndex, int count)
    {
        if (count <= 0 || CharacterCount == 0) return string.Empty;
        int start = Math.Clamp(startIndex, 0, CharacterCount);
        int end = Math.Clamp(startIndex + count, start, CharacterCount);
        return Text[_textOffsets[start].._textOffsets[end]];
    }

    public int CharacterIndexFromTextOffset(int textOffset)
    {
        if (CharacterCount == 0) return 0;
        int offset = Math.Clamp(textOffset, 0, Text.Length);
        if (offset == Text.Length) return CharacterCount;
        // Find the last character whose text starts at or before this offset.
        // Omitted characters share offsets with the next emitted character;
        // Array.BinarySearch can return any duplicate and select an omitted one.
        int low = 0;
        int high = CharacterCount;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (_textOffsets[middle] <= offset) low = middle + 1;
            else high = middle;
        }
        return Math.Max(0, low - 1);
    }

    public PdfTextHit? HitTest(
        double x,
        double y,
        bool nearestOnLine = false,
        double xTolerance = 1,
        double yTolerance = 1)
    {
        if (_lines.Length == 0) return null;

        if (!nearestOnLine)
        {
            return FindHit(
                x, y, nearestOnLine: false, xTolerance, yTolerance,
                columnBands: null,
                skipWhitespace: false, requireOnText: true);
        }

        // While dragging, a pointer in a column gutter must resolve to the
        // column on its own side of the gutter's centre line, not to whichever
        // character happens to be closest. Edge behaves the same way because
        // PDFium looks for a character within a radius (20pt) around the
        // pointer and then picks the caret side from the character box.
        //
        // A gutter is detected from the visible-glyph gaps of the lines near
        // the pointer: every line that participates must leave the same
        // horizontal band empty. Using several lines keeps a paragraph's short
        // last line (whose local gap is much wider than the real gutter) from
        // moving the centre line to the left.
        ColumnBand[] columnBands = FindColumnBands(y);
        if (columnBands.Length == 0)
        {
            return FindHit(
                x, y, nearestOnLine: true, xTolerance, yTolerance,
                columnBands: null,
                skipWhitespace: false, requireOnText: false);
        }

        // Text under the pointer always wins, even when the line spans the
        // gutter (a title or a figure caption). Only blank paper is resolved
        // against the gutter boundary.
        PdfTextHit? onText = FindHit(
            x, y, nearestOnLine: true, xTolerance, yTolerance,
            columnBands: null,
            skipWhitespace: false, requireOnText: true);
        if (onText is not null) return onText;

        bool pointerIsInGutter = false;
        foreach (ColumnBand band in columnBands)
        {
            if (x >= band.Left && x <= band.Right)
            {
                pointerIsInGutter = true;
                break;
            }
        }

        return FindHit(
            x, y, nearestOnLine: true, xTolerance, yTolerance,
            columnBands,
            skipWhitespace: pointerIsInGutter, requireOnText: false);
    }

    private PdfTextHit? FindHit(
        double x,
        double y,
        bool nearestOnLine,
        double xTolerance,
        double yTolerance,
        ColumnBand[]? columnBands,
        bool skipWhitespace,
        bool requireOnText)
    {
        int bestCharacter = -1;
        bool bestIsOnText = false;
        bool bestIsOnInk = false;
        double bestDistance = double.PositiveInfinity;
        foreach (TextLine line in _lines)
        {
            if (y < line.Bounds.B - yTolerance || y > line.Bounds.T + yTolerance) continue;

            // Several characters can share an x position (kerning, overlapping
            // text objects). A fixed +/-2 window can silently miss the glyph.
            foreach (PdfTextCharacter character in line.Characters)
            {
                if (skipWhitespace && IsLayoutWhitespace(character.Unicode)) continue;
                if (columnBands is not null &&
                    IsExcludedByColumnBands(character, x, columnBands))
                {
                    continue;
                }
                Consider(character);
            }
        }

        if (bestCharacter < 0) return null;
        PdfTextCharacter selected = Characters[bestCharacter];
        int caret = x < selected.LooseBounds.CenterX ? bestCharacter : bestCharacter + 1;
        return new PdfTextHit(bestCharacter, caret, bestIsOnText);

        void Consider(PdfTextCharacter character)
        {
            PdfRect bounds = character.LooseBounds;
            bool isOnInk = IsVisibleGlyph(character, CropBox) &&
                           InkBounds(character).Contains(x, y);
            bool isOnText = isOnInk || bounds.Contains(x, y, xTolerance, nearestOnLine ? yTolerance : 0);
            if (requireOnText && !isOnText) return;

            PdfRect distanceBounds = isOnInk ? InkBounds(character) : bounds;
            double dx = Math.Max(Math.Max(distanceBounds.L - x, x - distanceBounds.R), 0);
            double dy = Math.Max(Math.Max(distanceBounds.B - y, y - distanceBounds.T), 0);
            double distance = dx * dx + dy * dy;
            // PDFium's positional hit test checks the tight glyph first.
            // Loose padding from a neighbour must not steal that glyph's hit.
            if (bestCharacter >= 0)
            {
                if (bestIsOnInk && !isOnInk) return;
                if (bestIsOnInk == isOnInk &&
                    (distance > bestDistance || distance == bestDistance && character.Index >= bestCharacter)) return;
            }
            bestDistance = distance;
            bestCharacter = character.Index;
            bestIsOnText = isOnText;
            bestIsOnInk = isOnInk;
        }
    }

    /// <summary>
    /// Finds the horizontal bands that are empty on at least two lines near
    /// <paramref name="y"/>. Only visible glyphs take part, so leading or
    /// trailing space characters cannot move a column boundary.
    /// </summary>
    private ColumnBand[] FindColumnBands(double y)
    {
        int closestLine = FindClosestLine(y);
        var probeGaps = new List<ProbeGap>();
        int first = Math.Max(0, closestLine - 4);
        int last = Math.Min(_lines.Length - 1, closestLine + 4);
        for (int lineIndex = first; lineIndex <= last; lineIndex++)
        {
            TextLine line = _lines[lineIndex];
            double verticalDistance = y < line.Bounds.B
                ? line.Bounds.B - y
                : y > line.Bounds.T ? y - line.Bounds.T : 0;
            if (verticalDistance > ColumnProbeRadius) continue;
            foreach (ColumnGap gap in line.ColumnGaps)
                probeGaps.Add(new ProbeGap(gap.Left, gap.Right, lineIndex));
        }
        if (probeGaps.Count < 2) return [];

        var events = new List<GapEvent>(probeGaps.Count * 2);
        foreach (ProbeGap gap in probeGaps)
        {
            events.Add(new GapEvent(gap.Left, 1, gap.LineIndex));
            events.Add(new GapEvent(gap.Right, -1, gap.LineIndex));
        }
        events.Sort(static (left, right) =>
            left.X != right.X ? left.X.CompareTo(right.X) : left.Delta.CompareTo(right.Delta));

        var activeLines = new HashSet<int>();
        var bands = new List<ColumnBand>();
        bool hasBand = false;
        double bandLeft = 0;
        double bandRight = 0;
        int index = 0;
        while (index < events.Count)
        {
            double eventX = events[index].X;
            while (index < events.Count && events[index].X == eventX)
            {
                GapEvent gapEvent = events[index++];
                if (gapEvent.Delta < 0) activeLines.Remove(gapEvent.LineIndex);
                else activeLines.Add(gapEvent.LineIndex);
            }

            if (index >= events.Count) break;
            double nextX = events[index].X;
            if (nextX <= eventX) continue;

            if (activeLines.Count >= 2)
            {
                if (!hasBand)
                {
                    bandLeft = eventX;
                    hasBand = true;
                }
                bandRight = nextX;
            }
            else if (hasBand)
            {
                if (bandRight - bandLeft >= _minColumnBandWidth)
                    bands.Add(new ColumnBand(bandLeft, bandRight));
                hasBand = false;
            }
        }
        if (hasBand && bandRight - bandLeft >= _minColumnBandWidth)
            bands.Add(new ColumnBand(bandLeft, bandRight));
        return bands.ToArray();
    }

    /// <summary>
    /// Rejects a character that lies on the far side of a detected gutter's
    /// centre line. Characters whose ink crosses the centre line are kept, so
    /// text spanning both columns (a title, a figure caption, a table row) is
    /// not excluded; on-text hits are resolved before this filter runs.
    /// </summary>
    private static bool IsExcludedByColumnBands(
        PdfTextCharacter character,
        double x,
        ColumnBand[] bands)
    {
        PdfRect ink = InkBounds(character);
        foreach (ColumnBand band in bands)
        {
            if (x <= band.Midline)
            {
                if (ink.L >= band.Midline) return true;
            }
            else if (ink.R <= band.Midline)
            {
                return true;
            }
        }
        return false;
    }

    public IReadOnlyList<PdfRect> GetMergedRects(int startIndex, int count)
    {
        if (count <= 0 || CharacterCount == 0) return [];
        int start = Math.Clamp(startIndex, 0, CharacterCount);
        int end = Math.Clamp(startIndex + count, start, CharacterCount);
        var rects = new List<(PdfRect Bounds, int Line)>();
        PdfRect? current = null;
        int currentLine = -1;

        for (int index = start; index < end; index++)
        {
            PdfTextCharacter character = Characters[index];
            if (!IsVisible(character)) continue;
            (double top, double bottom, int line) = _selectionVerticalBounds[index];
            PdfRect bounds = ClipToCrop(new PdfRect(
                character.Bounds.L, top, character.Bounds.R, bottom));
            if (bounds is not { Width: > 0, Height: > 0 }) continue;

            if (current is null)
            {
                current = bounds;
                currentLine = line;
                continue;
            }

            PdfRect previous = current.Value;
            bool sameLine = line == currentLine &&
                            bounds.L >= previous.R - Math.Max(1, previous.Height * 0.25);
            if (sameLine)
                current = previous.Union(bounds);
            else
            {
                rects.Add((previous, currentLine));
                current = bounds;
                currentLine = line;
            }
        }

        if (current is not null) rects.Add((current.Value, currentLine));
        return MergeOverlappingRects(rects);
    }

    private static IReadOnlyList<PdfRect> MergeOverlappingRects(IReadOnlyList<(PdfRect Bounds, int Line)> rects)
    {
        var merged = new List<(PdfRect Bounds, int Line)>(rects);
        bool changed;
        do
        {
            changed = false;
            for (int first = 0; first < merged.Count && !changed; first++)
            {
                for (int second = first + 1; second < merged.Count; second++)
                {
                    if (merged[first].Line != merged[second].Line) continue;
                    PdfRect left = merged[first].Bounds;
                    PdfRect right = merged[second].Bounds;
                    bool horizontalOverlap = right.L <= left.R + 0.5 && left.L <= right.R + 0.5;
                    if (!horizontalOverlap) continue;

                    merged[first] = (left.Union(right), merged[first].Line);
                    merged.RemoveAt(second);
                    changed = true;
                    break;
                }
            }
        } while (changed);

        return merged.Select(item => item.Bounds).ToArray();
    }

    public (int Start, int Count) GetWordRange(int characterIndex)
    {
        if (characterIndex < 0 || characterIndex >= CharacterCount) return (0, 0);
        if (!IsWordCharacter(Characters[characterIndex].Unicode)) return (characterIndex, 1);

        int start = characterIndex;
        int end = characterIndex + 1;
        while (start > 0 && IsWordCharacter(Characters[start - 1].Unicode)) start--;
        while (end < CharacterCount && IsWordCharacter(Characters[end].Unicode)) end++;
        return (start, end - start);
    }

    private bool IsVisible(PdfTextCharacter character) =>
        character.HasGeometry && character.Bounds.Intersects(CropBox);

    private PdfRect ClipToCrop(PdfRect bounds) => new(
        Math.Max(bounds.L, CropBox.L),
        Math.Min(bounds.T, CropBox.T),
        Math.Min(bounds.R, CropBox.R),
        Math.Max(bounds.B, CropBox.B));

    private TextLine[] BuildLines()
    {
        PdfTextCharacter[] visible = Characters
            .Where(character => character.LooseBounds is { Width: > 0, Height: > 0 } &&
                                character.LooseBounds.Intersects(CropBox))
            .OrderByDescending(character => character.BaselineY ?? character.LooseBounds.CenterY)
            .ThenBy(character => character.LooseBounds.CenterX)
            .ToArray();
        var lines = new List<TextLine>();
        List<PdfTextCharacter>? current = null;
        PdfRect currentBounds = default;

        foreach (PdfTextCharacter character in visible)
        {
            PdfRect bounds = character.LooseBounds;
            if (current is not null)
            {
                // Compare with a fixed character, never the growing union.
                // The latter allows overlapping loose boxes to chain through
                // an entire paragraph and turns hit-test groups into blocks.
                if (SharesTextLine(current[0], character))
                {
                    current.Add(character);
                    currentBounds = currentBounds.Union(bounds).Union(InkBounds(character));
                    continue;
                }
            }

            if (current is not null)
                lines.Add(new TextLine(current, currentBounds, CropBox, _minColumnGapWidth));
            current = [character];
            currentBounds = bounds.Union(InkBounds(character));
        }

        if (current is not null)
            lines.Add(new TextLine(current, currentBounds, CropBox, _minColumnGapWidth));
        return lines.OrderByDescending(line => line.Bounds.CenterY).ToArray();
    }

    private static bool SharesTextLine(PdfTextCharacter first, PdfTextCharacter second)
    {
        double minHeight = Math.Min(first.LooseBounds.Height, second.LooseBounds.Height);
        if (first.BaselineY is { } firstBaseline && second.BaselineY is { } secondBaseline)
            return Math.Abs(firstBaseline - secondBaseline) <= Math.Max(0.25, minHeight * 0.05);

        // Fallback for callers without native origins. Chromium requires 80%
        // vertical overlap before merging adjacent horizontal text runs.
        PdfRect left = first.LooseBounds;
        PdfRect right = second.LooseBounds;
        double overlap = Math.Min(left.T, right.T) - Math.Max(left.B, right.B);
        double unionHeight = Math.Max(left.T, right.T) - Math.Min(left.B, right.B);
        return overlap >= minHeight || overlap >= unionHeight * 0.8;
    }

    private (double Top, double Bottom, int Line)[] BuildSelectionVerticalBounds()
    {
        // Cache a common ink height for each line/column segment, including
        // unselected glyphs, so dragging across ascenders and descenders cannot
        // change the height. Loose font boxes are only a fallback, not padding.
        var result = new (double Top, double Bottom, int Line)[CharacterCount];
        foreach (PdfTextCharacter character in Characters)
            result[character.Index] = (character.Bounds.T, character.Bounds.B, -character.Index - 1);

        var segments = new List<SelectionSegment>();
        var previousRow = new List<SelectionSegment>();
        foreach (TextLine line in _lines)
        {
            var row = new List<SelectionSegment>();
            int start = 0;
            for (int index = 1; index <= line.Characters.Length; index++)
            {
                if (index < line.Characters.Length)
                {
                    PdfRect previous = line.Characters[index - 1].LooseBounds;
                    PdfRect next = line.Characters[index].LooseBounds;
                    // Hit-test lines may span columns. Do not let a large font
                    // in a separate column inflate this column's line height.
                    if (next.L - previous.R <= Math.Max(previous.Height, next.Height) * 2)
                        continue;
                }

                row.Add(MeasureSelectionSegment(line, start, index));
                start = index;
            }
            LimitSelectionPadding(previousRow, row);
            segments.AddRange(row);
            previousRow = row;
        }

        for (int selectionLine = 0; selectionLine < segments.Count; selectionLine++)
        {
            SelectionSegment segment = segments[selectionLine];
            for (int member = segment.Start; member < segment.End; member++)
                result[segment.Line.Characters[member].Index] = (
                    segment.Bounds.T + segment.Padding,
                    segment.Bounds.B - segment.Padding,
                    selectionLine);
        }
        return result;
    }

    private SelectionSegment MeasureSelectionSegment(TextLine line, int start, int end)
    {
        PdfRect? ink = null;
        PdfRect loose = line.Characters[start].LooseBounds;
        for (int index = start; index < end; index++)
        {
            PdfTextCharacter character = line.Characters[index];
            loose = loose.Union(character.LooseBounds);
            if (IsLayoutWhitespace(character.Unicode) || !character.HasGeometry ||
                !character.Bounds.Intersects(CropBox)) continue;
            ink = ink is { } bounds ? bounds.Union(character.Bounds) : character.Bounds;
        }

        // PDF points, applied once before zoom. A segment without usable ink
        // retains the old loose bounds without adding a second layer of space.
        return new SelectionSegment(line, start, end, ink ?? loose,
            ink is { } glyphs ? Math.Clamp(glyphs.Height * 0.05, 0.25, 0.75) : 0);
    }

    private static void LimitSelectionPadding(
        List<SelectionSegment> upperRow, List<SelectionSegment> lowerRow)
    {
        // Rows and their column segments are already ordered. Each segment is
        // visited at most twice; remote columns must not consume its padding.
        int upper = 0;
        int lower = 0;
        while (upper < upperRow.Count && lower < lowerRow.Count)
        {
            SelectionSegment above = upperRow[upper];
            SelectionSegment below = lowerRow[lower];
            if (above.Bounds.L < below.Bounds.R && below.Bounds.L < above.Bounds.R)
            {
                double halfGap = Math.Max(0, (above.Bounds.B - below.Bounds.T) / 2);
                above.Padding = Math.Min(above.Padding, halfGap);
                below.Padding = Math.Min(below.Padding, halfGap);
            }
            if (above.Bounds.R <= below.Bounds.R) upper++;
            else lower++;
        }
    }

    private sealed class SelectionSegment(
        TextLine line, int start, int end, PdfRect bounds, double padding)
    {
        public TextLine Line { get; } = line;
        public int Start { get; } = start;
        public int End { get; } = end;
        public PdfRect Bounds { get; } = bounds;
        public double Padding { get; set; } = padding;
    }

    private static double MeasureMedianGlyphHeight(
        IReadOnlyList<PdfTextCharacter> characters,
        PdfRect cropBox)
    {
        var heights = new List<double>();
        foreach (PdfTextCharacter character in characters)
        {
            if (IsLayoutWhitespace(character.Unicode)) continue;
            PdfRect ink = InkBounds(character);
            if (ink.Width <= 0 || ink.Height <= 0 || !ink.Intersects(cropBox)) continue;
            heights.Add(ink.Height);
        }
        if (heights.Count == 0) return 0;
        heights.Sort();
        return heights[heights.Count / 2];
    }

    private static bool IsVisibleGlyph(PdfTextCharacter character, PdfRect cropBox)
    {
        if (IsLayoutWhitespace(character.Unicode)) return false;
        PdfRect ink = InkBounds(character);
        return ink is { Width: > 0, Height: > 0 } && ink.Intersects(cropBox);
    }

    /// <summary>Tight glyph box, falling back to the loose box when PDFium has no glyph box.</summary>
    private static PdfRect InkBounds(PdfTextCharacter character) =>
        character.Bounds is { Width: > 0, Height: > 0 } ? character.Bounds : character.LooseBounds;

    private static bool IsLayoutWhitespace(uint unicode)
    {
        if (unicode == 0 || unicode > 0x10FFFF) return true;
        if (unicode <= char.MaxValue) return char.IsWhiteSpace((char)unicode);
        UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(
            char.ConvertFromUtf32((int)unicode), 0);
        return category is UnicodeCategory.SpaceSeparator
            or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator;
    }

    private int FindClosestLine(double y)
    {
        int low = 0;
        int high = _lines.Length - 1;
        while (low <= high)
        {
            int middle = low + (high - low) / 2;
            if (_lines[middle].Bounds.CenterY > y) low = middle + 1;
            else high = middle - 1;
        }
        return Math.Clamp(low, 0, _lines.Length - 1);
    }

    private static bool IsWordCharacter(uint unicode)
    {
        if (unicode == '_') return true;
        if (unicode == 0 || unicode > 0x10FFFF) return false;
        UnicodeCategory category = unicode <= char.MaxValue
            ? char.GetUnicodeCategory((char)unicode)
            : CharUnicodeInfo.GetUnicodeCategory(char.ConvertFromUtf32((int)unicode), 0);
        return category is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter
            or UnicodeCategory.OtherLetter or UnicodeCategory.DecimalDigitNumber
            or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber;
    }

    private readonly record struct ColumnGap(double Left, double Right);

    private readonly record struct ColumnBand(double Left, double Right)
    {
        public double Midline => (Left + Right) / 2;
    }

    private readonly record struct ProbeGap(double Left, double Right, int LineIndex);

    private readonly record struct GapEvent(double X, int Delta, int LineIndex);

    private sealed class TextLine
    {
        public TextLine(
            IEnumerable<PdfTextCharacter> characters,
            PdfRect bounds,
            PdfRect cropBox,
            double minColumnGapWidth)
        {
            Characters = characters.OrderBy(character => character.LooseBounds.CenterX).ToArray();
            Bounds = bounds;
            PdfTextCharacter[] visibleGlyphs = Characters
                .Where(character => IsVisibleGlyph(character, cropBox))
                .OrderBy(character => InkBounds(character).L)
                .ToArray();
            ColumnGaps = BuildColumnGaps(visibleGlyphs, minColumnGapWidth);
        }

        public PdfTextCharacter[] Characters { get; }
        public PdfRect Bounds { get; }
        public ColumnGap[] ColumnGaps { get; }

        private static ColumnGap[] BuildColumnGaps(
            PdfTextCharacter[] visibleGlyphs,
            double minColumnGapWidth)
        {
            var gaps = new List<ColumnGap>(visibleGlyphs.Length);
            for (int i = 1; i < visibleGlyphs.Length; i++)
            {
                double left = InkBounds(visibleGlyphs[i - 1]).R;
                double right = InkBounds(visibleGlyphs[i]).L;
                if (right - left >= minColumnGapWidth)
                    gaps.Add(new ColumnGap(left, right));
            }
            return gaps.ToArray();
        }
    }
}
