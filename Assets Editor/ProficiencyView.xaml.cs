using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Catalog = Assets_Editor.MainWindow.Catalog;

namespace Assets_Editor;

public partial class ProficiencyView : UserControl
{
    private sealed record Row(long Id, string Name)
    {
        public string Label => $"{Id}  {Name}";
    }

    private readonly DatEditor editor;
    private readonly bool picker;
    private JArray records = [];
    private List<Row> rows = [];
    private Catalog? loaded;
    private bool initialized;
    private int? preferredId;
    private JArray? baseline;
    private bool saving;
    private bool pendingDeletion;
    private bool Dirty => pendingDeletion || baseline != null && !JToken.DeepEquals(baseline, records);
    private readonly EditHistory draftHistory = new();
    private JObject? lastEdit;
    private Point panStart;
    private Vector panOffset;
    internal bool EditRequested { get; private set; }
    private JObject? Current => Records.SelectedItems.Count == 1
        ? records.OfType<JObject>().FirstOrDefault(r => r.Value<int>("ProficiencyId") == SelectedId) : null;
    internal int? SelectedId => Records.SelectedItem is Row row ? (int)row.Id : null;

    internal ProficiencyView(DatEditor editor, bool picker)
    {
        this.editor = editor;
        this.picker = picker;
        InitializeComponent();
        if (!picker)
            InitializeEditing();
        EditorTools.Visibility = picker ? Visibility.Collapsed : Visibility.Visible;
        PreviewTitle.Visibility = Edit.Visibility = picker ? Visibility.Visible : Visibility.Collapsed;
        Save.Visibility = AddLevel.Visibility = picker ? Visibility.Collapsed : Visibility.Visible;
        if (!picker)
            SheetControls.Margin = new Thickness(0, 0, AddLevel.Width + AddLevel.Margin.Left + AddLevel.Margin.Right, 0);
        PickerTools.Visibility = picker ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            editor.ProficienciesChanged += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => editor.ProficienciesChanged -= Refresh;
    }

    internal void SelectId(int? id)
    {
        preferredId = id;
        if (batchChange && id != SelectedId)
            DiscardDraft(id);
        if (Search.Text.Length > 0)
            Search.Text = "";
        else if (initialized)
            SelectRow(Records.Items.Cast<Row>());
        Refresh();
    }

    private void Refresh()
    {
        var entry = MainWindow.catalog.FirstOrDefault(c => c.Type == "proficiencies");
        if (initialized && (entry == loaded || !saving && Dirty))
        {
            RefreshItems();
            return;
        }

        try
        {
            records = DatEditor.LoadProficiencies();
            if (records.Any(r => r is not JObject || r["ProficiencyId"]?.Type != JTokenType.Integer ||
                r["Levels"] is not JArray levels || levels.Any(l => l is not JObject || l["Perks"] is not JArray perks ||
                perks.Any(p => p is not JObject || p["Type"]?.Type != JTokenType.Integer))))
                throw new InvalidDataException("Invalid proficiency data.");
            BuildRows();
            if (rows.DistinctBy(r => r.Id).Count() != rows.Count)
                throw new InvalidDataException("Duplicate proficiency IDs.");
            loaded = entry;
            baseline = picker ? null : (JArray)records.DeepClone();
            ResetDraft();
            Save.IsEnabled = false;
            initialized = true;
            Filter();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                                    or InvalidCastException or OverflowException or FormatException)
        {
            initialized = false;
            baseline = null;
            ResetDraft();
            Save.IsEnabled = false;
            records = [];
            rows = [];
            Filter();
            Heading.Text = ex.Message;
        }
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => Filter();

    private void Filter()
    {
        string search = Search.Text.Trim();
        var matches = rows.Where(r => r.Label.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        changingSelection = true;
        Records.SelectedItem = null;
        Records.ItemsSource = matches;
        changingSelection = false;
        SelectRow(matches);
    }

    private void SelectRow(IEnumerable<Row> matches)
    {
        Records.SelectedItem = matches.FirstOrDefault(r => r.Id == preferredId) ?? matches.FirstOrDefault();
        if (Records.SelectedItem != null)
            Records.ScrollIntoView(Records.SelectedItem);
        else
            Render();
    }

    private void RecordChanged(object sender, SelectionChangedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        if (changingSelection)
            return;
        if (SelectedId is not int id)
        {
            Render();
            return;
        }
        bool differentRecord = lastEdit?.Value<int>("ProficiencyId") != id || Records.SelectedItems.Count > 1;
        bool discard = batchChange ? !SelectedRows().SequenceEqual(batchSelection) : differentRecord && lastEdit != null;
        if (discard && Dirty)
        {
            var selection = SelectedRows();
            DiscardDraft(id);
            SelectRecords(selection);
            return;
        }
        if (differentRecord && !batchChange)
            ResetDraft();
        preferredId = id;
        if (!picker && Current != null)
            lastEdit ??= (JObject)Current.DeepClone();
        Render();
    }

    private void ResetDraft()
    {
        draftHistory.Clear();
        batchChange = false;
        batchSelection = [];
        pendingDeletion = false;
        lastEdit = null;
    }

    private void DiscardDraft(int? nextId)
    {
        preferredId = nextId;
        if (loaded != MainWindow.catalog.FirstOrDefault(c => c.Type == "proficiencies"))
        {
            initialized = false;
            Refresh();
            return;
        }
        records = (JArray)baseline!.DeepClone();
        ResetDraft();
        UpdateRecords(nextId);
    }

    private void SheetScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        ScrollLeft.IsEnabled = Sheet.HorizontalOffset > 0;
        ScrollRight.IsEnabled = Sheet.HorizontalOffset < Sheet.ScrollableWidth;
    }

    private void ScrollLeftClicked(object sender, RoutedEventArgs e) => ScrollLevel(-1);
    private void ScrollRightClicked(object sender, RoutedEventArgs e) => ScrollLevel(1);

    private void ScrollLevel(int direction)
    {
        if (Levels.Children.Count == 0)
            return;
        double width = Sheet.ExtentWidth / Levels.Children.Count;
        Sheet.ScrollToHorizontalOffset(Sheet.HorizontalOffset + direction * width);
    }

    private void SheetMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!picker && e.ChangedButton == MouseButton.Left)
            BeginSheetSelection(e);
        if (e.ChangedButton != MouseButton.Middle || !Sheet.CaptureMouse())
            return;
        panStart = e.GetPosition(Sheet);
        panOffset = new Vector(Sheet.HorizontalOffset, Sheet.VerticalOffset);
        Sheet.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    private void SheetMouseMove(object sender, MouseEventArgs e)
    {
        if (!picker && !marqueeStart.HasValue && e.MiddleButton != MouseButtonState.Pressed)
            TrackLevel(e.GetPosition(Sheet));
        if (marqueeStart.HasValue)
            UpdateMarquee(e.GetPosition(Sheet));
        if (!Sheet.IsMouseCaptured || e.MiddleButton != MouseButtonState.Pressed)
            return;
        Vector offset = panOffset + (panStart - e.GetPosition(Sheet));
        Sheet.ScrollToHorizontalOffset(offset.X);
        Sheet.ScrollToVerticalOffset(offset.Y);
        e.Handled = true;
    }

    private void SheetMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && pressedLevel.HasValue)
        {
            FinishLevelDrag(e.GetPosition(Sheet));
            e.Handled = true;
            return;
        }
        if (e.ChangedButton == MouseButton.Left && marqueeStart.HasValue)
            Sheet.ReleaseMouseCapture();
        if (e.ChangedButton != MouseButton.Middle || !Sheet.IsMouseCaptured)
            return;
        Sheet.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void SheetLostCapture(object sender, MouseEventArgs e)
    {
        Sheet.ForceCursor = false;
        Sheet.Cursor = null;
        pressedLevel = null;
        movingLevel = false;
        HighlightLevel(null);
        marqueeStart = null;
        Marquee.Visibility = Visibility.Collapsed;
    }

    private void SheetWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
            return;
        e.Handled = true;
        Zoom(e.Delta / (double)Mouse.MouseWheelDeltaForOneLine, e.GetPosition(Sheet));
    }

    private void ZoomInClicked(object sender, RoutedEventArgs e) => Zoom(1, SheetCenter);
    private void ZoomOutClicked(object sender, RoutedEventArgs e) => Zoom(-1, SheetCenter);
    private Point SheetCenter => new(Sheet.ViewportWidth / 2, Sheet.ViewportHeight / 2);

    private void Zoom(double steps, Point cursor)
    {
        double scale = Math.Clamp(SheetScale.ScaleX + steps * 0.1, 0.5, 2.5);
        if (scale == SheetScale.ScaleX)
            return;
        Point anchor = Sheet.TranslatePoint(cursor, Levels);
        SheetScale.ScaleX = SheetScale.ScaleY = scale;
        ZoomIn.IsEnabled = scale < 2.5;
        ZoomOut.IsEnabled = scale > 0.5;
        Sheet.UpdateLayout();
        Vector shift = Levels.TranslatePoint(anchor, Sheet) - cursor;
        Sheet.ScrollToHorizontalOffset(Sheet.HorizontalOffset + shift.X);
        Sheet.ScrollToVerticalOffset(Sheet.VerticalOffset + shift.Y);
    }

    private void RefreshItems()
    {
        var id = Records.SelectedItems.Count == 1 ? SelectedId : null;
        var items = MainWindow.appearances.Object.Where(item =>
            item.Flags?.Proficiency is { HasProficiencyId: true } flag && flag.ProficiencyId == id)
            .OrderBy(item => item.Id).Select(item => new Row(item.Id, item.Name)).ToList();
        Items.ItemsSource = items;
        ItemCount.Text = $"Items ({items.Count})";
    }

    private void Render()
    {
        RefreshItems();
        ClearPerkSelection(true);
        HighlightLevel(null);
        Levels.Children.Clear();
        var record = Current;
        Heading.Text = record == null ? "" : $"{record["ProficiencyId"]}  {record["Name"]}   ·   v{record["Version"]}";
        Rename.IsEnabled = Delete.IsEnabled = AddLevel.IsEnabled = Edit.IsEnabled = Choose.IsEnabled = record != null && !pendingDeletion;
        Duplicate.IsEnabled = Records.SelectedItems.Count > 0 && !pendingDeletion;
        New.IsEnabled = initialized && Records.SelectedItems.Count < 2;
        if (Records.SelectedItems.Count > 1)
            Heading.Text = $"{Records.SelectedItems.Count} selected";
        if (pendingDeletion)
        {
            Heading.Text += "  ·  Pending deletion";
            return;
        }
        if (record?["Levels"] is not JArray levels)
            return;

        for (int i = 0; i < levels.Count; i++)
        {
            int index = i;
            var bonuses = (JArray)levels[i]!["Perks"]!;
            var column = new DockPanel { MinWidth = 105, Background = Brushes.Transparent };
            var frame = new Border
            {
                BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0),
                Child = column
            };
            frame.SetResourceReference(Border.BorderBrushProperty, "MaterialDesignDivider");
            Levels.Children.Add(frame);
            var header = new DockPanel { Height = 32 };
            header.SetResourceReference(Panel.BackgroundProperty, "MaterialDesignToolBarBackground");
            DockPanel.SetDock(header, Dock.Top);
            column.Children.Add(header);
            if (!picker)
            {
                var remove = IconButton(PackIconKind.Delete, "Remove level", () => RemoveLevel(index));
                DockPanel.SetDock(remove, Dock.Right);
                header.Children.Add(remove);
                var add = IconButton(PackIconKind.Plus, "Add perk", () => ModifyPerk(bonuses, null));
                add.Margin = new Thickness(2, 2, 2, 8);
                DockPanel.SetDock(add, Dock.Bottom);
                column.Children.Add(add);
                MakeDropTarget(column, bonuses, null);
                column.MouseRightButtonDown += (_, e) => ShowPasteMenu(column, bonuses, e);
                header.Tag = index;
                header.Cursor = Cursors.Hand;
                header.ToolTip = "Drag to swap levels";
                remove.Cursor = Cursors.Arrow;
            }

            var title = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            title.Children.Add(new Image { Source = ProficiencyIcons.Star, Width = 12, Margin = new Thickness(0, 0, 5, 0) });
            title.Children.Add(new TextBlock { Text = $"{i + 1}" });
            header.Children.Add(title);
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3) };
            column.Children.Add(stack);
            foreach (var bonus in bonuses.Cast<JObject>())
            {
                var tile = ProficiencyIcons.Preview(bonus);
                if (!picker)
                    EnableEditing(tile, bonuses, bonus);
                stack.Children.Add(tile);
            }
        }
    }

    private static Button IconButton(PackIconKind kind, string tooltip, Action action)
    {
        var button = new Button
        {
            Content = new PackIcon { Kind = kind, Width = 16, Height = 16 },
            ToolTip = tooltip, Width = 28, Height = 28, Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        button.Click += (_, _) => action();
        return button;
    }

    private void EnableEditing(Grid tile, JArray bonuses, JObject bonus)
    {
        var remove = IconButton(PackIconKind.Delete, "Remove perk", () =>
        {
            bonus.Remove();
            Changed();
        });
        remove.HorizontalAlignment = HorizontalAlignment.Right;
        remove.VerticalAlignment = VerticalAlignment.Top;
        remove.Visibility = Visibility.Hidden;
        tile.Children.Add(remove);
        tile.MouseEnter += (_, _) => remove.Visibility = Visibility.Visible;
        tile.MouseLeave += (_, _) => remove.Visibility = Visibility.Hidden;
        tile.Cursor = Cursors.Hand;
        tile.ToolTip = "Double-click to edit · Drag to move";
        tile.Tag = bonus;
        tiles.Add(bonus, tile);
        tile.MouseLeftButtonDown += (_, e) => PerkPressed(tile, bonus, e);
        tile.MouseLeftButtonUp += (_, _) =>
        {
            if (dragStart.HasValue && dragSource == bonus && selectedPerks.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
                SelectPerk(bonus, ModifierKeys.None);
            dragStart = null;
        };
        tile.MouseRightButtonDown += (_, e) => PerkMenu(tile, bonus, e);
        tile.MouseMove += (_, e) => StartDrag(tile, e, bonus);
        MakeDropTarget(tile, bonuses, bonus);
    }

    private void MakeDropTarget(Panel target, JArray bonuses, JObject? before)
    {
        target.AllowDrop = true;
        var marker = new Border
        {
            Height = 2, Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        marker.SetResourceReference(Border.BackgroundProperty, "EditorAccent");
        DockPanel.SetDock(marker, Dock.Bottom);
        target.Children.Add(marker);
        target.DragLeave += (_, _) => marker.Visibility = Visibility.Collapsed;
        target.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetData(typeof(JObject)) is JObject source && source.Root == records && source != before
                ? DragDropEffects.Move : DragDropEffects.None;
            marker.VerticalAlignment = before == null || e.GetPosition(target).Y > target.ActualHeight / 2
                ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            marker.Visibility = e.Effects == DragDropEffects.Move ? Visibility.Visible : Visibility.Collapsed;
            e.Handled = true;
        };
        target.Drop += (_, e) =>
        {
            e.Handled = true;
            marker.Visibility = Visibility.Collapsed;
            if (e.Data.GetData(typeof(JObject)) is not JObject source || source.Root != records || source == before)
                return;
            bool after = before != null && e.GetPosition(target).Y > target.ActualHeight / 2;
            MovePerk(source, bonuses, before, after);
        };
    }

    private void MovePerk(JObject source, JArray destination, JObject? target, bool after)
    {
        if (selectedPerks.Contains(source) && selectedPerks.Count > 1)
        {
            MoveSelection(destination, target, after);
            return;
        }
        var origin = (JArray)source.Parent!;
        int from = origin.IndexOf(source);
        int to = target == null ? destination.Count : destination.IndexOf(target) + (after ? 1 : 0);
        if (origin == destination && from < to)
            to--;
        if (origin == destination && from == to)
            return;
        source.Remove();
        destination.Insert(to, source);
        Changed();
        SelectPerks([source]);
    }

    private void ItemOpened(object sender, MouseButtonEventArgs e)
    {
        if (!picker && Items.SelectedItem is Row row && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(Items, source) is ListBoxItem)
            editor.OpenProficiencyItem((uint)row.Id);
    }

    private void ChooseRecord(object sender, RoutedEventArgs e) => Window.GetWindow(this).DialogResult = true;

    private void OpenEditor(object sender, RoutedEventArgs e)
    {
        EditRequested = true;
        Window.GetWindow(this).DialogResult = false;
    }

    private void Changed()
    {
        var before = lastEdit!;
        var after = (JObject)Current!.DeepClone();
        if (!JToken.DeepEquals(before, after))
            draftHistory.Add("edit proficiency", () => RestoreEdit(before), () => RestoreEdit(after));
        lastEdit = after;
        Save.IsEnabled = Dirty;
        Render();
    }

    private void RestoreEdit(JObject snapshot)
    {
        Current!.Replace(snapshot.DeepClone());
        lastEdit = snapshot;
        UpdateRecords(SelectedId);
    }

    private void SaveClicked(object sender, RoutedEventArgs e) => SaveChanges();

    private bool SaveChanges()
    {
        if (!Dirty)
            return true;
        var owner = Window.GetWindow(this);
        if (loaded != MainWindow.catalog.FirstOrDefault(c => c.Type == "proficiencies"))
        {
            MessageBox.Show(owner, "The project proficiencies changed during editing. Undo that change before saving.");
            return false;
        }
        if (pendingDeletion && MainWindow.appearances.Object.Any(item =>
            item.Flags?.Proficiency is { HasProficiencyId: true } flag && flag.ProficiencyId == SelectedId))
        {
            MessageBox.Show(owner, "An item still uses a deleted proficiency.");
            return false;
        }
        try
        {
            saving = true;
            var updated = records;
            if (pendingDeletion)
            {
                updated = (JArray)records.DeepClone();
                updated.RemoveAt(records.IndexOf(Current!));
            }
            editor.SaveProficiencies(updated, "edit proficiencies");
            Refresh();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, ex.Message);
            return false;
        }
        finally
        {
            saving = false;
        }
    }

    internal bool ConfirmClose()
    {
        if (!Dirty)
            return true;
        var choice = MessageBox.Show(Window.GetWindow(this), "Save changes to proficiencies?", "Proficiency Editor",
            MessageBoxButton.YesNoCancel);
        if (choice == MessageBoxResult.Yes)
            return SaveChanges();
        if (choice != MessageBoxResult.No)
            return false;
        DiscardDraft(SelectedId);
        return true;
    }

    private void BuildRows()
    {
        rows = records.Cast<JObject>().Select(r => new Row(r.Value<int>("ProficiencyId"), r.Value<string>("Name") ?? ""))
                .ToList();
    }

    private void UpdateRecords(int? id)
    {
        BuildRows();
        preferredId = id;
        Save.IsEnabled = Dirty;
        if (Search.Text.Length > 0)
            Search.Text = "";
        else
            Filter();
    }

    private void NewRecord(object sender, RoutedEventArgs e)
    {
        if (!initialized || Records.SelectedItems.Count > 1)
            return;
        int id = 1;
        while (rows.Any(r => r.Id == id))
            id++;
        var record = new JObject { ["ProficiencyId"] = id, ["Version"] = 1, ["Name"] = "", ["Levels"] = new JArray() };
        if (!ProficiencyDialog.EditRecord(this, record, rows.Select(r => r.Id)))
            return;
        if (Dirty)
            DiscardDraft(SelectedId);
        ResetDraft();
        records.Add(record);
        UpdateRecords(record.Value<int>("ProficiencyId"));
    }

    private void EditRecord(object sender, RoutedEventArgs e)
    {
        if (Current != null && ProficiencyDialog.EditRecord(this, Current, null))
        {
            Changed();
            UpdateRecords(SelectedId);
        }
    }

    private void DeleteRecord(object sender, RoutedEventArgs e)
    {
        if (Current == null)
            return;
        RefreshItems();
        if (Items.Items.Count > 0)
        {
            MessageBox.Show(Window.GetWindow(this), "Remove the proficiency from its items before deleting it.");
            return;
        }
        if (MessageBox.Show(Window.GetWindow(this), $"Delete {Heading.Text}?", "Proficiency",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            return;
        draftHistory.Add("delete proficiency", () => SetPendingDeletion(false), () => SetPendingDeletion(true));
        SetPendingDeletion(true);
    }

    private void SetPendingDeletion(bool deleted)
    {
        pendingDeletion = deleted;
        Save.IsEnabled = Dirty;
        Render();
    }

    private void AddLevelClicked(object sender, RoutedEventArgs e)
    {
        var levels = (JArray)Current!["Levels"]!;
        levels.Add(new JObject { ["Perks"] = new JArray() });
        Changed();
    }

    private void RemoveLevel(int index)
    {
        ((JArray)Current!["Levels"]!).RemoveAt(index);
        Changed();
    }

    private void ModifyPerk(JArray bonuses, JObject? original)
    {
        var bonus = original ?? new JObject { ["Type"] = 0, ["Value"] = 1 };
        if (!ProficiencyDialog.EditPerk(this, editor, bonus))
            return;
        if (original == null)
            bonuses.Add(bonus);
        Changed();
    }
}
