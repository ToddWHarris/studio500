namespace Studio500.View.Editor;

sealed class UndoStack
{
    readonly Stack<(string Name, Action Undo, Action Redo)> _undo = new();
    readonly Stack<(string Name, Action Undo, Action Redo)> _redo = new();
    public bool IsUndoing { get; private set; }
    public event Action? Changed;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoName => _undo.Count > 0 ? _undo.Peek().Name : null;
    public string? RedoName => _redo.Count > 0 ? _redo.Peek().Name : null;

    public void Do(string name, Action apply, Action revert)
    {
        if (IsUndoing) return;
        apply();
        _undo.Push((name, revert, apply));
        _redo.Clear();
        Changed?.Invoke();
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var s = _undo.Pop();
        IsUndoing = true;
        try { s.Undo(); }
        finally { IsUndoing = false; }
        _redo.Push(s);
        Changed?.Invoke();
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        var s = _redo.Pop();
        IsUndoing = true;
        try { s.Redo(); }
        finally { IsUndoing = false; }
        _undo.Push(s);
        Changed?.Invoke();
    }

    public void RecordAlreadyApplied(string name, Action redo, Action undo)
    {
        if (IsUndoing) return;
        _undo.Push((name, undo, redo));
        _redo.Clear();
        Changed?.Invoke();
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        Changed?.Invoke();
    }
}
