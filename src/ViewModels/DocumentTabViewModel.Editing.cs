using CommunityToolkit.Mvvm.Input;

namespace pdf_fluent.ViewModels;

public sealed partial class DocumentTabViewModel
{
    // One inverse operation per user gesture, shared by all document edit types.
    // Keep this on the document so switching tabs preserves each tab's history.
    private readonly List<Action> _documentUndoHistory = [];
    private bool _isSavingDocumentEdits;

    public bool CanUndo => !_disposed && !_isSavingDocumentEdits &&
        HasUnsavedHighlights && _documentUndoHistory.Count > 0;

    private void RecordDocumentEdit(Action undo)
    {
        _documentUndoHistory.Add(undo);
        ClearUndoHistoryIfClean();
        UndoCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    public void Undo()
    {
        if (!CanUndo) return;
        Action undo = _documentUndoHistory[^1];
        _documentUndoHistory.RemoveAt(_documentUndoHistory.Count - 1);
        undo();
        ClearUndoHistoryIfClean();
        UndoCommand.NotifyCanExecuteChanged();
    }

    private void ClearUndoHistoryIfClean()
    {
        // A save takes a snapshot before its asynchronous write. Its prefix must
        // remain intact until the save completes, even if later edits cancel out.
        if (!_isSavingDocumentEdits && !HasUnsavedHighlights)
            _documentUndoHistory.Clear();
    }

    private void ResetDocumentUndoHistory()
    {
        _documentUndoHistory.Clear();
        UndoCommand.NotifyCanExecuteChanged();
    }
}
