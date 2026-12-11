using CommunityToolkit.Mvvm.ComponentModel;

namespace pdf_fluent.ViewModels;

public enum PaperTone { White, Sepia, Dark }

public sealed partial class DocumentTabViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWhitePaper))]
    [NotifyPropertyChangedFor(nameof(IsSepiaPaper))]
    [NotifyPropertyChangedFor(nameof(IsDarkPaper))]
    private PaperTone _paperTone;

    public bool IsWhitePaper => PaperTone == PaperTone.White;
    public bool IsSepiaPaper => PaperTone == PaperTone.Sepia;
    public bool IsDarkPaper => PaperTone == PaperTone.Dark;
}
