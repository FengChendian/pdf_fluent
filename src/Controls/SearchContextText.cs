using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace pdf_fluent.Controls;

/// <summary>Escaped text runs rather than HTML; query changes refresh every visible snippet.</summary>
public sealed class SearchContextText : TextBlock
{
    public static readonly StyledProperty<string?> ContextProperty =
        AvaloniaProperty.Register<SearchContextText, string?>(nameof(Context));
    public static readonly StyledProperty<string?> QueryProperty =
        AvaloniaProperty.Register<SearchContextText, string?>(nameof(Query));
    public static readonly StyledProperty<bool> MatchCaseProperty =
        AvaloniaProperty.Register<SearchContextText, bool>(nameof(MatchCase));

    public string? Context { get => GetValue(ContextProperty); set => SetValue(ContextProperty, value); }
    public string? Query { get => GetValue(QueryProperty); set => SetValue(QueryProperty, value); }
    public bool MatchCase { get => GetValue(MatchCaseProperty); set => SetValue(MatchCaseProperty, value); }

    protected override Type StyleKeyOverride => typeof(TextBlock);
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ContextProperty && change.Property != QueryProperty && change.Property != MatchCaseProperty) return;
        Inlines ??= new InlineCollection();
        Inlines.Clear();
        string text = Context ?? string.Empty;
        string query = Query?.Trim() ?? string.Empty;
        int offset = 0;
        while (query.Length > 0 && offset < text.Length)
        {
            int match = text.IndexOf(query, offset, MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
            if (match < 0) break;
            if (match > offset) Inlines.Add(new Run(text[offset..match]));
            Inlines.Add(new Run(text.Substring(match, query.Length))
            {
                Background = new SolidColorBrush(Color.Parse("#FEF08A")),
                Foreground = new SolidColorBrush(Color.Parse("#18181B")),
                FontWeight = FontWeight.SemiBold,
            });
            offset = match + query.Length;
        }
        if (offset < text.Length) Inlines.Add(new Run(text[offset..]));
    }
}
