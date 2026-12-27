using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Assets_Editor;

public partial class ProficiencyView
{
    private const string PerkClipboardFormat = "AssetsEditor.ProficiencyPerks";
    private static readonly Cursor MoveCursor = Cursors.SizeAll;
    private readonly Dictionary<JObject, Grid> tiles = new();
    private readonly HashSet<JObject> selectedPerks = [];
    private JObject? anchorPerk;
    private JArray? lastColumn;
    private Point? marqueeStart;
    private Point? dragStart;
    private object? dragSource;
    private int? pressedLevel;
    private Point levelStart;
    private bool movingLevel;
    private Border? highlightedLevel;
    private sealed record RecordDrag(ProficiencyView Owner, int[] Ids);
    private bool changingSelection;
    private bool batchChange;
    private int[] batchSelection = [];

    private void InitializeEditing()
    {
        PreviewKeyDown += EditorKeyDown;
        Records.SelectionMode = SelectionMode.Extended;
        Records.AllowDrop = true;
        Sheet.MouseLeave += (_, _) => HighlightLevel(null);
        Records.PreviewMouseLeftButtonDown += RecordPressed;
        Records.PreviewMouseLeftButtonUp += FinishRecordClick;
        Records.PreviewMouseMove += RecordMouseMove;
        Records.DragOver += RecordDragOver;
        Records.Drop += RecordDrop;
    }

    private int[] SelectedRows() => Records.SelectedItems.Cast<Row>().Select(row => (int)row.Id).ToArray();

    private void SelectRecords(int[] ids)
    {
        changingSelection = true;
        Records.UnselectAll();
        foreach (var row in Records.Items.Cast<Row>().Where(row => ids.Contains((int)row.Id)))
            Records.SelectedItems.Add(row);
        changingSelection = false;
        if (Records.SelectedItem != null)
            Records.ScrollIntoView(Records.SelectedItem);
        UpdateSelection();
    }

    private void DuplicateRecords(object sender, RoutedEventArgs e)
    {
        var selected = SelectedRows();
        if (selected.Length == 0 || pendingDeletion)
            return;
        var used = rows.Select(row => row.Id).ToHashSet();
        var copies = new List<int>();
        int id = 1;
        foreach (var source in records.OfType<JObject>().Where(r => selected.Contains(r.Value<int>("ProficiencyId"))).ToArray())
        {
            while (used.Contains(id))
                id++;
            var copy = (JObject)source.DeepClone();
            copy["ProficiencyId"] = id;
            records.Add(copy);
            copies.Add(id++);
        }
        StageListChange(copies.ToArray());
    }

    private void StageListChange(int[] selection)
    {
        ResetDraft();
        batchChange = true;
        batchSelection = selection;
        BuildRows();
        changingSelection = true;
        Search.Text = "";
        Records.ItemsSource = rows;
        changingSelection = false;
        Save.IsEnabled = Dirty;
        SelectRecords(selection);
    }

    private void RecordPressed(object sender, MouseButtonEventArgs e)
    {
        dragStart = null;
        dragSource = null;
        if (ItemsControl.ContainerFromElement(Records, e.OriginalSource as DependencyObject) is not ListBoxItem item)
            return;
        dragStart = e.GetPosition(Records);
        dragSource = item.DataContext;
        if (item.IsSelected && Records.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
            e.Handled = true;
    }

    private void FinishRecordClick(object sender, MouseButtonEventArgs e)
    {
        if (dragStart != null && dragSource is Row row && Records.SelectedItems.Count > 1 &&
            Keyboard.Modifiers == ModifierKeys.None)
            SelectRecords([(int)row.Id]);
        dragStart = null;
    }

    private void RecordMouseMove(object sender, MouseEventArgs e)
    {
        if (dragSource is Row row && CanDrag(Records, e))
        {
            var ids = SelectedRows();
            if (!ids.Contains((int)row.Id))
                return;
            DragDrop.DoDragDrop(Records, new RecordDrag(this, ids), DragDropEffects.Move);
        }
    }

    private void RecordDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetData(typeof(RecordDrag)) is RecordDrag drag && drag.Owner == this
            ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
        if (e.Effects == DragDropEffects.None)
            return;
        double y = e.GetPosition(Records).Y;
        if (y < 18 || y > Records.ActualHeight - 18)
        {
            var scroll = Utils.FindVisualChild<ScrollViewer>(Records);
            if (y < 18)
                scroll?.LineUp();
            else
                scroll?.LineDown();
        }
    }

    private void RecordDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(typeof(RecordDrag)) is not RecordDrag drag || drag.Owner != this)
            return;
        var item = ItemsControl.ContainerFromElement(Records, e.OriginalSource as DependencyObject) as ListBoxItem;
        int? target = item?.DataContext is Row row ? (int)row.Id : null;
        ReorderRecords(drag.Ids, target, item != null && e.GetPosition(item).Y > item.ActualHeight / 2);
    }

    private void ReorderRecords(int[] ids, int? target, bool after)
    {
        if (target.HasValue && ids.Contains(target.Value))
            return;
        var moving = records.OfType<JObject>().Where(r => ids.Contains(r.Value<int>("ProficiencyId"))).ToArray();
        foreach (var record in moving)
            record.Remove();
        int index = target.HasValue ? records.IndexOf(records.First(r => r.Value<int>("ProficiencyId") == target)) : records.Count;
        if (target.HasValue && after)
            index++;
        foreach (var record in moving)
            records.Insert(index++, record);
        StageListChange(ids);
    }

    private void EditorKeyDown(object sender, KeyEventArgs e)
    {
        if (Search.IsKeyboardFocusWithin)
            return;
        draftHistory.HandleKey(e);
        if (e.Handled || Current == null || pendingDeletion)
            return;
        if (e.Key == Key.Delete && selectedPerks.Count > 0)
            DeletePerks();
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C && selectedPerks.Count > 0)
            CopyPerks();
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V)
            PastePerks();
        else
            return;
        e.Handled = true;
    }

    private void ClearPerkSelection(bool reset)
    {
        SelectPerks([]);
        anchorPerk = null;
        if (reset)
        {
            tiles.Clear();
            if (lastColumn?.Root != records || Current == null || lastColumn.Ancestors().All(a => a != Current))
                lastColumn = null;
        }
    }

    private void SelectPerks(IEnumerable<JObject> bonuses)
    {
        selectedPerks.Clear();
        foreach (var bonus in bonuses)
        {
            selectedPerks.Add(bonus);
            lastColumn = (JArray)bonus.Parent!;
        }
        foreach (var (bonus, tile) in tiles)
        {
            if (selectedPerks.Contains(bonus))
                tile.SetResourceReference(Panel.BackgroundProperty, "MaterialDesignSelection");
            else
                tile.Background = Brushes.Transparent;
        }
    }

    private void PerkPressed(Grid tile, JObject bonus, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Sheet.Focus();
        if (e.ClickCount == 2 && Keyboard.Modifiers == ModifierKeys.None &&
            selectedPerks.Count == 1 && selectedPerks.Contains(bonus))
        {
            dragStart = null;
            EditSelectedPerk();
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.None || !selectedPerks.Contains(bonus) || selectedPerks.Count == 1)
            SelectPerk(bonus, Keyboard.Modifiers);
        else
            lastColumn = (JArray)bonus.Parent!;
        dragSource = bonus;
        dragStart = selectedPerks.Contains(bonus) ? e.GetPosition(tile) : null;
    }

    private void SelectPerk(JObject bonus, ModifierKeys modifiers)
    {
        if (modifiers.HasFlag(ModifierKeys.Shift) && anchorPerk != null && tiles.ContainsKey(anchorPerk))
        {
            var order = tiles.Keys.ToList();
            int first = order.IndexOf(anchorPerk);
            int last = order.IndexOf(bonus);
            SelectPerks(order.Skip(Math.Min(first, last)).Take(Math.Abs(first - last) + 1));
        }
        else
        {
            if (modifiers.HasFlag(ModifierKeys.Control))
                SelectPerks(selectedPerks.Contains(bonus) ? selectedPerks.Where(p => p != bonus).ToArray() : selectedPerks.Append(bonus).ToArray());
            else
                SelectPerks([bonus]);
            anchorPerk = bonus;
        }
        lastColumn = (JArray)bonus.Parent!;
    }

    private void PerkMenu(Grid tile, JObject bonus, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Sheet.Focus();
        if (!selectedPerks.Contains(bonus))
            SelectPerk(bonus, ModifierKeys.None);
        var menu = new ContextMenu { PlacementTarget = tile, Placement = PlacementMode.MousePoint };
        void Add(string name, Action action)
        {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (selectedPerks.Count == 1)
            Add("Edit", EditSelectedPerk);
        Add("Copy", CopyPerks);
        Add("Delete", DeletePerks);
        menu.IsOpen = true;
    }

    private void EditSelectedPerk()
    {
        if (selectedPerks.Count != 1)
            return;
        var bonus = selectedPerks.Single();
        ModifyPerk((JArray)bonus.Parent!, bonus);
    }

    private void DeletePerks()
    {
        foreach (var bonus in selectedPerks)
            bonus.Remove();
        Changed();
    }

    private void CopyPerks()
    {
        var copy = new JArray(tiles.Keys.Where(selectedPerks.Contains));
        try
        {
            Clipboard.SetData(PerkClipboardFormat, copy.ToString(Formatting.None));
        }
        catch (ExternalException ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message);
        }
    }

    private void PastePerks()
    {
        var column = ColumnUnderPointer() ?? lastColumn;
        if (column != null)
            PasteInto(column);
    }

    private void ShowPasteMenu(DockPanel column, JArray bonuses, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source)
            return;
        for (var node = source; node != null && node != column; node = VisualTreeHelper.GetParent(node))
            if (node is ButtonBase or DockPanel { Tag: int } or Grid { Tag: JObject })
                return;
        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = column, Placement = PlacementMode.MousePoint };
        var paste = new MenuItem { Header = "Paste", IsEnabled = ReadClipboardPerks() != null };
        paste.Click += (_, _) => PasteInto(bonuses);
        menu.Items.Add(paste);
        menu.IsOpen = true;
    }

    private static JObject[]? ReadClipboardPerks()
    {
        try
        {
            if (Clipboard.GetData(PerkClipboardFormat) is not string text)
                return null;
            var copy = JArray.Parse(text);
            if (copy.Count == 0 || copy.Any(p => p is not JObject bonus || !IsPasteable(bonus)))
                return null;
            var added = copy.Cast<JObject>().ToArray();
            copy.Clear();
            return added;
        }
        catch (Exception ex) when (ex is ExternalException or JsonException or OverflowException or InvalidCastException)
        {
            return null;
        }
    }

    private static bool IsPasteable(JObject bonus)
    {
        if (bonus["Type"]?.Type != JTokenType.Integer)
            return false;
        int type = bonus.Value<int>("Type");
        if (type < 0 || (type == 32 ? bonus["Probability"] == null : bonus["Value"] == null))
            return false;
        foreach (var key in new[] { "SkillId", "ElementId", "DamageType", "SpellId", "AugmentType", "BestiaryId", "Range", "MissileId" })
            if (bonus[key] is { } field && (field.Type != JTokenType.Integer || field.Value<int>() < 0))
                return false;
        foreach (var key in new[] { "Value", "Probability", "Multiplier" })
            if (bonus[key] is { } field && (field.Type is not (JTokenType.Integer or JTokenType.Float) ||
                Math.Abs(field.Value<decimal>()) > decimal.MaxValue / 100))
                return false;
        return bonus["BestiaryName"] is null or { Type: JTokenType.String };
    }

    private void PasteInto(JArray column)
    {
        if (column.Root != records || Current == null || pendingDeletion ||
            !column.Ancestors().Contains(Current) || ReadClipboardPerks() is not { } added)
            return;
        foreach (var bonus in added)
            column.Add(bonus);
        Changed();
        SelectPerks(added);
    }

    private JArray? ColumnUnderPointer()
    {
        int? index = LevelAt(Mouse.GetPosition(Sheet));
        return index.HasValue ? (JArray)Current!["Levels"]![index.Value]!["Perks"]! : null;
    }

    private int? LevelAt(Point point)
    {
        if (point.X < 0 || point.Y < 0 || point.X >= Sheet.ViewportWidth || point.Y >= Sheet.ViewportHeight)
            return null;
        Point local = Sheet.TranslatePoint(point, Levels);
        for (int i = 0; i < Levels.Children.Count; i++)
        {
            var column = (Border)Levels.Children[i];
            if (new Rect(column.TranslatePoint(new Point(), Levels), column.RenderSize).Contains(local))
                return i;
        }
        return null;
    }

    private void HighlightLevel(int? index)
    {
        var next = index.HasValue ? (Border)Levels.Children[index.Value] : null;
        if (highlightedLevel == next)
            return;
        if (highlightedLevel != null)
            SetLevelHighlight(highlightedLevel, false);
        highlightedLevel = next;
        if (next != null)
            SetLevelHighlight(next, true);
    }

    private static void SetLevelHighlight(Border column, bool active)
    {
        if (active) column.SetResourceReference(Border.BackgroundProperty, "EditorAccentTint");
        else column.ClearValue(Border.BackgroundProperty);
        var header = (DockPanel)((DockPanel)column.Child).Children[0];
        header.SetResourceReference(Panel.BackgroundProperty, active ? "MaterialDesignSelection" : "MaterialDesignToolBarBackground");
    }

    private void BeginSheetSelection(MouseButtonEventArgs e)
    {
        dragStart = null;
        if (Current == null || pendingDeletion || e.OriginalSource is not DependencyObject source ||
            Utils.FindAncestorOrSelf<ButtonBase>(source) != null || Utils.FindAncestorOrSelf<ScrollBar>(source) != null)
            return;
        for (var node = source; node != null && node != Sheet; node = VisualTreeHelper.GetParent(node))
        {
            if (node is Grid { Tag: JObject })
                return;
            if (node is DockPanel { Tag: int index })
            {
                if (Sheet.CaptureMouse())
                {
                    pressedLevel = index;
                    levelStart = e.GetPosition(Sheet);
                    Sheet.Cursor = MoveCursor;
                    Sheet.ForceCursor = true;
                    e.Handled = true;
                }
                return;
            }
        }
        Sheet.Focus();
        ClearPerkSelection(false);
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) || !Sheet.CaptureMouse())
            return;
        marqueeStart = e.GetPosition(Sheet);
        UpdateMarquee(marqueeStart.Value);
        e.Handled = true;
    }

    private void UpdateMarquee(Point position)
    {
        var area = new Rect(marqueeStart!.Value, position);
        Canvas.SetLeft(Marquee, area.Left);
        Canvas.SetTop(Marquee, area.Top);
        Marquee.Width = area.Width;
        Marquee.Height = area.Height;
        Marquee.Visibility = Visibility.Visible;
        SelectPerks(tiles.Where(pair => area.IntersectsWith(pair.Value.TransformToAncestor(Sheet)
            .TransformBounds(new Rect(pair.Value.RenderSize)))).Select(pair => pair.Key));
        anchorPerk = selectedPerks.FirstOrDefault();
    }

    private bool CanDrag(FrameworkElement element, MouseEventArgs e)
    {
        if (dragStart is not Point origin || e.LeftButton != MouseButtonState.Pressed)
            return false;
        Vector delta = e.GetPosition(element) - origin;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return false;
        dragStart = null;
        return true;
    }

    private void StartDrag(Grid tile, MouseEventArgs e, JObject bonus)
    {
        if (dragSource != bonus || !selectedPerks.Contains(bonus) || !CanDrag(tile, e))
            return;
        tile.GiveFeedback += PerkDragFeedback;
        try
        {
            DragDrop.DoDragDrop(tile, new DataObject(typeof(JObject), bonus), DragDropEffects.Move);
        }
        finally
        {
            tile.GiveFeedback -= PerkDragFeedback;
            Mouse.UpdateCursor();
        }
    }

    private static void PerkDragFeedback(object sender, GiveFeedbackEventArgs e)
    {
        if (e.Effects != DragDropEffects.Move)
            return;
        e.UseDefaultCursors = false;
        Mouse.SetCursor(MoveCursor);
        e.Handled = true;
    }

    private void MoveSelection(JArray destination, JObject? target, bool after)
    {
        if (target != null && selectedPerks.Contains(target))
            return;
        var moving = tiles.Keys.Where(selectedPerks.Contains).ToArray();
        foreach (var bonus in moving)
            bonus.Remove();
        int index = target == null ? destination.Count : destination.IndexOf(target) + (after ? 1 : 0);
        foreach (var bonus in moving)
            destination.Insert(index++, bonus);
        Changed();
        SelectPerks(moving);
    }

    private void TrackLevel(Point point)
    {
        int? target = LevelAt(point);
        if (pressedLevel.HasValue && !movingLevel)
        {
            Vector delta = point - levelStart;
            movingLevel = Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                          Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance;
        }
        HighlightLevel(movingLevel && target == pressedLevel ? null : target);
    }

    private void FinishLevelDrag(Point point)
    {
        int? source = pressedLevel;
        int? target = LevelAt(point);
        bool swap = movingLevel;
        Sheet.ReleaseMouseCapture();
        if (swap && source is int from && target is int to)
            SwapLevels(from, to);
        HighlightLevel(target);
    }

    private void SwapLevels(int from, int to)
    {
        var levels = (JArray)Current!["Levels"]!;
        if (from == to || from < 0 || to < 0 || from >= levels.Count || to >= levels.Count)
            return;
        var source = levels[from]!;
        levels[from] = levels[to]!.DeepClone();
        levels[to] = source;
        Changed();
    }
}
