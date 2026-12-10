using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

public sealed class PdfSearchShortcutTests
{
    [AvaloniaTheory]
    [InlineData("initial")]
    [InlineData("toolbar")]
    [InlineData("reader")]
    public async Task CtrlFOpensSearchAndFocusesAndSelectsTheQueryFromAnyWorkspaceFocus(string focusTarget)
    {
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        using var vm = new MainViewModel();
        await document.LoadAsync();
        vm.OpenDocuments.Add(document);
        vm.SelectedDocument = document;
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            window.UpdateLayout();
            var reader = window.GetVisualDescendants().OfType<PdfDocumentView>().Single();
            Control? focus = focusTarget switch
            {
                "toolbar" => Named<Button>(window, "OpenNewPdfButton"),
                "reader" => reader.DocumentScroller,
                _ => null,
            };
            if (focus is not null) Assert.True(focus.Focus());
            if (focusTarget == "initial") Assert.False(reader.IsKeyboardFocusWithin);
            Assert.False(document.IsSearchPanelVisible);
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, "f");
            Assert.True(document.IsSearchPanelVisible);
            TextBox input = Named<TextBox>(reader, "SearchTextBox");
            Assert.True(input.IsFocused);

            input.Text = "text";
            input.SelectionStart = input.SelectionEnd = 4;
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, "f");
            Assert.True(input.IsFocused);
            Assert.Equal("text", input.SelectedText);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task CtrlFOnHomeDoesNotOpenSearchOnAnInactiveDocument()
    {
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        using var vm = new MainViewModel();
        await document.LoadAsync();
        vm.OpenDocuments.Add(document);
        vm.SelectedDocument = document;
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            window.UpdateLayout();
            vm.ShowHomeCommand.Execute(null);
            window.UpdateLayout();
            Assert.True(Named<Avalonia.Controls.Primitives.ToggleButton>(window, "WorkspaceTopTab").Focus());
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, "f");
            Assert.False(document.IsSearchPanelVisible);
            Assert.Null(vm.SelectedDocument);
        }
        finally
        {
            window.Close();
        }
    }
}
