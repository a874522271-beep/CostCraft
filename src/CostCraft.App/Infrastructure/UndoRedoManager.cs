using System.Text.Json;
using CostCraft.Domain.Models;

namespace CostCraft.App.Infrastructure;

/// <summary>
/// JSON-snapshot Undo/Redo stack (capacity 50) for CostProject.
/// </summary>
public sealed class UndoRedoManager
{
    private const int MaxCapacity = 50;
    private readonly Stack<string> _undoStack = new();
    private readonly Stack<string> _redoStack = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
    }

    public void RecordState(CostProject project)
    {
        var json = JsonSerializer.Serialize(project, JsonOptions);
        if (_undoStack.Count > 0 && _undoStack.Peek() == json)
            return;

        _undoStack.Push(json);
        if (_undoStack.Count > MaxCapacity)
        {
            var items = _undoStack.ToArray();
            _undoStack.Clear();
            foreach (var item in items.Take(MaxCapacity).Reverse())
                _undoStack.Push(item);
        }

        _redoStack.Clear();
    }

    public CostProject? Undo(CostProject current)
    {
        if (_undoStack.Count == 0)
            return null;

        _redoStack.Push(JsonSerializer.Serialize(current, JsonOptions));
        var previousJson = _undoStack.Pop();
        return JsonSerializer.Deserialize<CostProject>(previousJson, JsonOptions);
    }

    public CostProject? Redo(CostProject current)
    {
        if (_redoStack.Count == 0)
            return null;

        _undoStack.Push(JsonSerializer.Serialize(current, JsonOptions));
        var nextJson = _redoStack.Pop();
        return JsonSerializer.Deserialize<CostProject>(nextJson, JsonOptions);
    }
}
