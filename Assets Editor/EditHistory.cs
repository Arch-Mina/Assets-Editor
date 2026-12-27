using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace Assets_Editor;

internal sealed class EditHistory
{
    private sealed record Step(string Name, Action Undo, Action Redo, bool Local);
    private readonly LinkedList<Step> undo = [];
    private readonly LinkedList<Step> redo = [];
    private bool hasLocalSteps;

    public const int Maximum = 100000;
    public string? UndoName => undo.Last?.Value.Name;
    public string? RedoName => redo.Last?.Value.Name;
    public IEnumerable<string> Entries => redo.Select(step => $"Redo   {step.Name}")
        .Concat(undo.Reverse().Select(step => $"Undo   {step.Name}"));
    public event Action? Changed;
    public event Action<string>? Status;

    public void Add(string name, Action revert, Action apply, bool local = false)
    {
        redo.Clear();
        hasLocalSteps |= local;
        undo.AddLast(new Step(name, revert, apply, local));
        Trim();
    }

    public void Trim()
    {
        int limit = MainWindow.SettingsList.HistoryLimit;
        while (undo.Count + redo.Count > limit)
        {
            if (undo.Count > 0)
                undo.RemoveFirst();
            else
                redo.RemoveFirst();
        }
        Changed?.Invoke();
    }

    public void DiscardLocal()
    {
        if (!hasLocalSteps)
            return;
        hasLocalSteps = false;
        foreach (var stack in new[] { undo, redo })
        {
            for (var node = stack.Last; node != null;)
            {
                var previous = node.Previous;
                if (node.Value.Local)
                    stack.Remove(node);
                node = previous;
            }
        }
        Changed?.Invoke();
    }

    public void Clear()
    {
        hasLocalSteps = false;
        undo.Clear();
        redo.Clear();
        Changed?.Invoke();
    }

    public void Undo() => Move(undo, redo, true);
    public void Redo() => Move(redo, undo, false);

    public void HandleKey(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z)
            Undo();
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y ||
            Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z)
            Redo();
        else
            return;
        e.Handled = true;
    }

    private void Move(LinkedList<Step> source, LinkedList<Step> destination, bool reversing)
    {
        if (source.Last is not { } node)
        {
            Status?.Invoke(reversing ? "Nothing to undo" : "Nothing to redo");
            return;
        }
        source.RemoveLast();
        try
        {
            if (reversing)
                node.Value.Undo();
            else
                node.Value.Redo();
            destination.AddLast(node);
        }
        catch
        {
            source.AddLast(node);
            throw;
        }
        finally
        {
            Changed?.Invoke();
        }
        Status?.Invoke($"{(reversing ? "Undone" : "Redone")}: {node.Value.Name}");
    }
}
