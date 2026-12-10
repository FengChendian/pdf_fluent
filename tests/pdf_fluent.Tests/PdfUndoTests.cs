using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using pdf_fluent.Models;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

public sealed class PdfUndoTests
{
    [AvaloniaFact]
    public async Task EachHighlightAndDeletionIsUndoneInReverseOrderUntilClean()
    {
        using var service = new FakePdfDocumentService(1);
        var existing = new PdfHighlight(0, [new PdfRect(20, 750, 50, 738)], Colors.Yellow);
        service.InitialHighlights.Add(existing);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        Assert.False(document.CanUndo);

        await document.AddWordHighlightAsync(0, 1);
        PdfHighlight first = document.Highlights.Last();
        await document.AddWordHighlightAsync(0, 5);
        PdfHighlight second = document.Highlights.Last();
        Assert.True(document.RemoveHighlight(existing));
        Assert.True(document.RemoveHighlight(first));
        Assert.Equal([second], document.Highlights);

        document.Undo();
        Assert.Equal([first, second], document.Highlights);
        Assert.True(document.HasUnsavedHighlights);
        document.Undo();
        Assert.Equal([existing, first, second], document.Highlights);
        document.SelectedHighlight = second;
        document.Undo();
        Assert.Equal([existing, first], document.Highlights);
        Assert.Null(document.SelectedHighlight);
        Assert.True(document.CanUndo);
        Assert.Equal("unused *", document.DisplayFileName);

        document.Undo();
        Assert.Equal([existing], document.Highlights);
        Assert.False(document.HasUnsavedHighlights);
        Assert.False(document.CanUndo);
        Assert.False(document.UndoCommand.CanExecute(null));
        Assert.Equal("unused", document.DisplayFileName);
        document.Undo();
        Assert.Equal([existing], document.Highlights);
        Assert.Equal(0, service.SaveCallCount);
    }

    [AvaloniaFact]
    public async Task SeparateHighlightGesturesAcrossPagesRemainSeparateUndoSteps()
    {
        using var service = new FakePdfDocumentService(2);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        await document.AddWordHighlightAsync(0, 1);
        PdfHighlight first = Assert.Single(document.Highlights);
        await document.AddWordHighlightAsync(1, 5);

        document.Undo();
        Assert.Same(first, Assert.Single(document.Highlights));
        Assert.True(document.HasUnsavedHighlights);
        document.Undo();
        Assert.Empty(document.Highlights);
        Assert.False(document.HasUnsavedHighlights);
    }

    [AvaloniaFact]
    public async Task OneSelectionGestureCanBeUndoneWithoutLeavingPartialHighlights()
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        await document.AddHighlightAsync(new PdfTextRange(
            new PdfTextPosition(0, 4), new PdfTextPosition(2, 3)));
        Assert.Equal(3, document.Highlights.Count);

        document.Undo();
        Assert.Empty(document.Highlights);
        Assert.False(document.HasUnsavedHighlights);
        Assert.False(document.CanUndo);
    }

    [AvaloniaFact]
    public async Task ReturningToSavedStateEndsTheUndoRoundAndNoOpsDoNotAddSteps()
    {
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        await document.AddWordHighlightAsync(0, 1);
        PdfHighlight first = Assert.Single(document.Highlights);
        Assert.True(document.RemoveHighlight(first));
        Assert.False(document.CanUndo);
        document.Undo();
        Assert.Empty(document.Highlights);

        await document.AddWordHighlightAsync(0, 5);
        Assert.False(document.RemoveHighlight(first));
        await document.AddHighlightAsync(new PdfTextRange(
            new PdfTextPosition(0, 2), new PdfTextPosition(0, 2)));
        document.Undo();
        Assert.Empty(document.Highlights);
        Assert.False(document.HasUnsavedHighlights);
    }

    [AvaloniaFact]
    public async Task SuccessfulSaveStartsANewUndoRoundButFailedSavePreservesHistory()
    {
        string filePath = Path.GetTempFileName();
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel(filePath, service);
        try
        {
            await document.LoadAsync();
            await document.AddWordHighlightAsync(0, 1);
            PdfHighlight saved = Assert.Single(document.Highlights);
            Assert.True(await document.SaveHighlightsAsync());
            Assert.False(document.CanUndo);
            document.Undo();
            Assert.Same(saved, Assert.Single(document.Highlights));

            await document.AddWordHighlightAsync(0, 5);
            Assert.True(document.RemoveHighlight(saved));
            service.BeforeSaveHighlights = () => throw new IOException("Test save failure");
            Assert.False(await document.SaveHighlightsAsync());
            Assert.True(document.CanUndo);
            document.Undo();
            Assert.Equal(2, document.Highlights.Count);
            document.Undo();
            Assert.Same(saved, Assert.Single(document.Highlights));
            Assert.False(document.HasUnsavedHighlights);
            Assert.False(document.CanUndo);
            Assert.Null(document.HighlightErrorMessage);
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditsMadeDuringSaveRemainUndoableAgainstTheCommittedSnapshot(bool failSave)
    {
        string filePath = Path.GetTempFileName();
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel(filePath, service);
        using var saveGate = new ManualResetEventSlim(false);
        var saveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.BeforeSaveHighlights = () =>
        {
            saveStarted.SetResult();
            if (!saveGate.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            if (failSave) throw new IOException("Test save failure");
        };
        try
        {
            await document.LoadAsync();
            await document.AddWordHighlightAsync(0, 1);
            PdfHighlight saved = Assert.Single(document.Highlights);
            Task<bool> saving = document.SaveHighlightsAsync();
            await saveStarted.Task;
            Assert.False(document.CanUndo);
            document.Undo();
            Assert.Same(saved, Assert.Single(document.Highlights));
            Assert.True(document.RemoveHighlight(saved));
            Assert.False(document.HasUnsavedHighlights);
            saveGate.Set();
            Assert.Equal(!failSave, await saving);

            if (failSave)
            {
                Assert.False(document.HasUnsavedHighlights);
                Assert.False(document.CanUndo);
            }
            else
            {
                Assert.True(document.HasUnsavedHighlights);
                Assert.True(document.CanUndo);
                document.Undo();
                Assert.Same(saved, Assert.Single(document.Highlights));
                Assert.False(document.HasUnsavedHighlights);
                Assert.False(document.CanUndo);
            }
        }
        finally
        {
            saveGate.Set();
            File.Delete(filePath);
        }
    }

    [AvaloniaFact]
    public async Task ReloadDiscardsPreviousUndoHistory()
    {
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        await document.AddWordHighlightAsync(0, 1);
        Assert.True(document.CanUndo);
        await document.LoadAsync();
        Assert.False(document.CanUndo);
        document.Undo();
        Assert.Empty(document.Highlights);
        Assert.False(document.HasUnsavedHighlights);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CtrlZUndoesOneOperationFromTheReaderOrTabToolbar(bool toolbarFocus)
    {
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        using var vm = new MainViewModel();
        await document.LoadAsync();
        await document.AddWordHighlightAsync(0, 1);
        PdfHighlight first = Assert.Single(document.Highlights);
        await document.AddWordHighlightAsync(0, 5);
        vm.OpenDocuments.Add(document);
        vm.SelectedDocument = document;
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            window.UpdateLayout();
            var reader = window.GetVisualDescendants().OfType<PdfDocumentView>().Single();
            Control focus = toolbarFocus
                ? Named<Avalonia.Controls.Primitives.ToggleButton>(window, "TabSelectButton")
                : reader.DocumentScroller;
            Assert.True(focus.Focus());
            window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
            Assert.Same(first, Assert.Single(document.Highlights));
            Assert.True(document.HasUnsavedHighlights);
            window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
            Assert.Empty(document.Highlights);
            Assert.False(document.HasUnsavedHighlights);
            window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
            Assert.Empty(document.Highlights);
        }
        finally
        {
            vm.DocumentCloseConfirmation = _ => Task.FromResult(DocumentCloseDecision.Discard);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SwitchingTabsKeepsIndependentHistoryAndUndoingAllAllowsClosingWithoutAPrompt()
    {
        using var service = new FakePdfDocumentService(1);
        using var first = new DocumentTabViewModel("first.pdf", service);
        using var second = new DocumentTabViewModel("second.pdf", service);
        using var vm = new MainViewModel();
        await first.LoadAsync();
        await second.LoadAsync();
        await first.AddWordHighlightAsync(0, 1);
        await second.AddWordHighlightAsync(0, 5);
        vm.OpenDocuments.Add(first);
        vm.OpenDocuments.Add(second);
        vm.SelectedDocument = first;
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            window.UpdateLayout();
            vm.SelectDocumentCommand.Execute(second);
            window.UpdateLayout();
            window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
            Assert.Empty(second.Highlights);
            Assert.False(second.HasUnsavedHighlights);
            Assert.Single(first.Highlights);
            Assert.True(first.CanUndo);

            vm.SelectDocumentCommand.Execute(first);
            window.UpdateLayout();
            window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
            Assert.Empty(first.Highlights);
            Assert.False(first.HasUnsavedHighlights);
            bool confirmationCalled = false;
            vm.DocumentCloseConfirmation = _ =>
            {
                confirmationCalled = true;
                return Task.FromResult(DocumentCloseDecision.Cancel);
            };
            await vm.CloseDocumentCommand.ExecuteAsync(first);
            Assert.False(confirmationCalled);
            Assert.DoesNotContain(first, vm.OpenDocuments);
        }
        finally
        {
            vm.DocumentCloseConfirmation = _ => Task.FromResult(DocumentCloseDecision.Discard);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task CtrlZInSearchInputDoesNotUndoDocumentEdits()
    {
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        await document.AddWordHighlightAsync(0, 1);
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Content = view, Width = 1200, Height = 900 };
        try
        {
            window.Show();
            document.ShowSearch();
            window.UpdateLayout();
            TextBox input = Named<TextBox>(view, "SearchTextBox");
            Assert.True(input.Focus());
            window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
            Assert.Single(document.Highlights);
            Assert.True(document.HasUnsavedHighlights);
            Assert.True(document.CanUndo);
            view.DocumentScroller.Focus();
            window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
            Assert.Empty(document.Highlights);
        }
        finally
        {
            window.Close();
        }
    }
}
