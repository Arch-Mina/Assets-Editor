using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using MaterialDesignThemes.Wpf;

namespace Assets_Editor;

public sealed class AssetListView : ListView
{
    private const int DefaultPreviewSize = 56;
    private const int MinPreviewSize = 32;
    private const int MaxPreviewSize = 160;

    public static readonly RoutedCommand ZoomIn = new();
    public static readonly RoutedCommand ZoomOut = new();
    public static readonly RoutedCommand ResetZoom = new();
    public static readonly DependencyProperty PreviewSizeProperty = DependencyProperty.RegisterAttached(
        nameof(PreviewSize), typeof(int), typeof(AssetListView),
        new FrameworkPropertyMetadata(DefaultPreviewSize, FrameworkPropertyMetadataOptions.Inherits));

    public static int GetPreviewSize(DependencyObject target) => (int)target.GetValue(PreviewSizeProperty);
    public static void SetPreviewSize(DependencyObject target, int value) => target.SetValue(PreviewSizeProperty, value);

    public int PreviewSize
    {
        get => (int)GetValue(PreviewSizeProperty);
        private set => SetValue(PreviewSizeProperty, value);
    }

    private object? rangeAnchor;

    public AssetListView()
    {
        CommandBindings.Add(new CommandBinding(ZoomIn, (_, _) => ChangeZoom(1), (_, e) => e.CanExecute = PreviewSize < MaxPreviewSize));
        CommandBindings.Add(new CommandBinding(ZoomOut, (_, _) => ChangeZoom(-1), (_, e) => e.CanExecute = PreviewSize > MinPreviewSize));
        CommandBindings.Add(new CommandBinding(ResetZoom, (_, _) => ChangeZoom(0), (_, e) => e.CanExecute = PreviewSize != DefaultPreviewSize));
    }

    private void ChangeZoom(int direction)
    {
        var current = FocusedItem() ?? SelectedItem;
        PreviewSize = direction == 0 ? DefaultPreviewSize : Math.Clamp(PreviewSize + direction * 8, MinPreviewSize, MaxPreviewSize);
        if (current != null)
        {
            UpdateLayout();
            ScrollIntoView(current);
        }
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (View == null && Keyboard.Modifiers == ModifierKeys.Control)
        {
            ChangeZoom(Math.Sign(e.Delta));
            e.Handled = true;
            return;
        }
        base.OnPreviewMouseWheel(e);
    }

    private object? FocusedItem()
    {
        if (ContainerFromElement(this, Keyboard.FocusedElement as DependencyObject) is ListViewItem container)
        {
            var item = ItemContainerGenerator.ItemFromContainer(container);
            if (SelectedItems.Contains(item))
                return item;
        }
        return null;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) &&
            ContainerFromElement(this, e.OriginalSource as DependencyObject) is ListViewItem container)
            rangeAnchor = ItemContainerGenerator.ItemFromContainer(container);
        base.OnPreviewMouseLeftButtonDown(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || View != null)
            return;

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.D0 or Key.NumPad0)
        {
            ChangeZoom(0);
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift) ||
            e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down) || Items.Count == 0)
            return;

        e.Handled = true;
        MoveSelection(e.Key, Keyboard.Modifiers == ModifierKeys.Shift);
    }

    private void MoveSelection(Key key, bool extend)
    {
        var current = FocusedItem() ?? SelectedItem;
        int index = current == null ? -1 : Items.IndexOf(current);
        int step = key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            Key.Up => -(Utils.FindVisualChild<AssetTilePanel>(this)?.Columns ?? 1),
            _ => Utils.FindVisualChild<AssetTilePanel>(this)?.Columns ?? 1
        };
        int next = index < 0 ? 0 : index + step;
        if (next < 0 || next >= Items.Count)
            return;

        var target = Items[next];
        if (!extend)
            rangeAnchor = target;
        else if (rangeAnchor == null || !SelectedItems.Contains(rangeAnchor))
            rangeAnchor = current ?? target;

        ScrollIntoView(target);
        if (ItemContainerGenerator.ContainerFromIndex(next) == null)
            UpdateLayout();
        (ItemContainerGenerator.ContainerFromIndex(next) as ListViewItem)?.Focus();
        SelectThrough(target);
    }

    internal void SelectThrough(object target)
    {
        if (rangeAnchor == null || !Items.Contains(rangeAnchor))
            rangeAnchor = SelectedItem ?? target;

        int start = Items.IndexOf(rangeAnchor);
        int end = Items.IndexOf(target);
        if (start >= 0 && end >= 0)
            SelectRange(Math.Min(start, end), Math.Abs(start - end) + 1);
    }

    public void SelectRange(int first, int count)
    {
        SetSelectedItems(Enumerable.Range(first, count).Select(index => Items[index]).ToArray());
    }
}

public partial class DatEditor
{
    private readonly Dictionary<ListView, (ViewBase View, Style Style, ItemsPanelTemplate Panel)> listViews = [];
    private AssetListView? dragList;
    private readonly DispatcherTimer hoverTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(150)
    };
    private ShowList? hoveredObject;
    private bool animateOnHover;
    private bool HoverOnly => animateOnHover && ObjListView.View == null;

    private void UpdateObjectHover(ShowList? item)
    {
        if (item == hoveredObject)
            return;

        bool wasAnimating = hoveredObject != null && !hoverTimer.IsEnabled;
        hoverTimer.Stop();
        var previous = hoveredObject;
        hoveredObject = item;
        if (wasAnimating && previous != null)
            AnimateSelectedListItem(previous);
        if (item != null)
            hoverTimer.Start();
    }

    private void OnObjectHover(object? sender, EventArgs e)
    {
        hoverTimer.Stop();
        if (HoverOnly && hoveredObject != null && hoveredObject == AssetAt(Mouse.DirectlyOver))
            AnimateSelectedListItem(hoveredObject);
        else
            hoveredObject = null;
    }
    private ShowList? pressedItem;
    private Point pressedAt;
    private uint[] draggedIds = [];
    private readonly List<(AdornerLayer Layer, DropFrame Frame)> outlined = [];
    private Point? dragPosition;
    private bool deferredClick;
    private long nextScroll;
    private bool spriteSwapEnabled;

    private void ToggleSpriteLock(object sender, RoutedEventArgs e)
    {
        spriteSwapEnabled = !spriteSwapEnabled;
        UpdateSpriteLock();
    }

    private void UpdateSpriteLock()
    {
        if (SpritesPane.Template?.FindName("SpriteLock", SpritesPane) is not Button button)
            return;
        ((PackIcon)button.Content).Kind = spriteSwapEnabled ? PackIconKind.LockOpen : PackIconKind.Lock;
        button.ToolTip = spriteSwapEnabled ? "Lock sprite swapping" : "Unlock sprite swapping";
    }

    private void ConfigureAssetList(ListView list)
    {
        list.ItemContainerStyle = (Style)FindResource("AssetListItem");
        listViews[list] = (list.View, list.ItemContainerStyle, list.ItemsPanel);
        list.AllowDrop = true;
        list.PreviewMouseLeftButtonDown += AssetMouseDown;
        list.PreviewMouseRightButtonDown += OpenAssetMenu;
        list.PreviewMouseLeftButtonUp += AssetMouseUp;
        list.PreviewMouseMove += AssetMouseMove;
        list.PreviewDragOver += AssetDragOver;
        list.PreviewDragLeave += (_, _) => ClearOutline();
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(AssetDragScrollChanged));
        list.PreviewDrop += AssetDrop;
    }

    private void RestoreAssetView(HeaderedContentControl pane, ListView list)
    {
        if (list == ObjListView)
        {
            animateOnHover = panes.Single(p => p.View == pane).Layout.AnimateOnHover;
            hoverTimer.Tick += OnObjectHover;
            list.PreviewMouseMove += (_, e) =>
            {
                if (HoverOnly)
                    UpdateObjectHover(AssetAt(e.OriginalSource));
            };
            list.MouseLeave += (_, _) => UpdateObjectHover(null);
        }
        if (panes.Single(p => p.View == pane).Layout.TileView)
            SetAssetView(list, true);
        pane.Loaded += (_, _) => UpdateViewIcon(pane, list);
    }

    private static void UpdateViewIcon(HeaderedContentControl pane, ListView list)
    {
        if (pane.Template?.FindName("ViewIcon", pane) is PackIcon icon)
            icon.Kind = list.View == null ? PackIconKind.ViewList : PackIconKind.ViewGrid;
        if (pane.Template?.FindName("TileZoom", pane) is Control zoom)
        {
            zoom.DataContext = list;
            zoom.Visibility = list.View == null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ToggleAssetView(object sender, RoutedEventArgs e)
    {
        var pane = (HeaderedContentControl)((Button)sender).TemplatedParent;
        var list = pane == ObjectsPane ? ObjListView : SprListView;
        if (list == ObjListView)
            UpdateObjectHover(null);
        (list == ObjListView ? thumbnails : spriteThumbnails).Clear();
        bool tiles = list.View != null;
        SetAssetView(list, tiles);
        panes.Single(p => p.View == pane).Layout.TileView = tiles;
        UpdateViewIcon(pane, list);
        if (list.SelectedItem != null)
            list.ScrollIntoView(list.SelectedItem);
        RefreshAssetThumbnails();
    }

    private void SetAssetView(ListView list, bool tiles)
    {
        var original = listViews[list];
        if (tiles)
        {
            list.View = null;
            list.ItemContainerStyle = (Style)FindResource("TileItem");
            list.ItemTemplate = (DataTemplate)FindResource("TileTemplate");
            list.ItemsPanel = (ItemsPanelTemplate)FindResource("TilePanel");
        }
        else
        {
            list.ItemTemplate = null;
            list.ItemsPanel = original.Panel;
            list.ItemContainerStyle = original.Style;
            list.View = original.View;
            ResizeSpriteColumn(list);
        }
    }

    private void RefreshAssetThumbnails()
    {
        thumbnails.Refresh(ObjListView, AnimateSelectedListItem);
        RefreshSpriteThumbnails();
    }

    private static ShowList? AssetAt(object? source) =>
        Utils.FindAncestorOrSelf<ListViewItem>(source as DependencyObject)?.Content as ShowList;

    private void OpenAssetMenu(object sender, MouseButtonEventArgs e)
    {
        var list = (AssetListView)sender;
        if (AssetAt(e.OriginalSource) is not { } item)
            return;

        e.Handled = true;
        if (!list.SelectedItems.Contains(item))
            list.SelectRange(list.Items.IndexOf(item), 1);
        var menu = new ContextMenu { PlacementTarget = list };
        void Add(string header, Action action)
        {
            var entry = new MenuItem { Header = header };
            entry.Click += (_, _) => action();
            menu.Items.Add(entry);
        }

        void AddButton(Button button, string? header = null)
        {
            if (button.IsVisible && button.IsEnabled)
                Add(header ?? (string)button.ToolTip, () => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
        }

        Add("Copy ID", () => ClipboardManager.CopyText(item.Id.ToString(), "ID", StatusBar));
        menu.Items.Add(new Separator());
        if (list == ObjListView)
        {
            if (list.View == null)
            {
                var hover = new MenuItem { Header = "Animate on hover only", IsCheckable = true, IsChecked = animateOnHover };
                hover.Click += (_, _) =>
                {
                    animateOnHover = hover.IsChecked;
                    panes.Single(p => p.View == ObjectsPane).Layout.AnimateOnHover = animateOnHover;
                    UpdateObjectHover(null);
                    thumbnails.Suspend();
                    thumbnails.Refresh(ObjListView, AnimateSelectedListItem);
                };
                menu.Items.Add(hover);
                menu.Items.Add(new Separator());
            }
            AddButton(ObjectClone);
            AddButton(CopyFlags);
            AddButton(PasteFlags);
            AddButton(ObjectSave);
            AddButton(NewObject);
            AddButton(DeleteObject);
            menu.Items.Add(new Separator());
            if (AddExportObjectCounter.IsVisible)
            {
                AddButton(AddExportObject, "Add to / remove from export list");
                Add("Clear export list", ClearExportList);
            }
            AddButton(ExportObject);
            AddButton(ImportObject);
            if (IsModern)
                Add("Add to Collection...", AddSelectedToCollection);
            menu.Items.Add(new Separator());
            Add("Convert to...", () => ShowConversionDialog(list));
            Add("Auto-detect bounding box / square", DetectSelectedBounds);
        }
        else
        {
            if (IsModern)
                Add("Edit Sprite", () => EditSprite(item));
            AddButton(SpriteExport);
            AddButton(OpenSpriteManager);
            AddButton(ImportSprite);
            AddButton(DeleteSprite);
            AddButton(ReplaceSprite);
        }
        menu.IsOpen = true;
    }

    private void AssetMouseDown(object sender, MouseButtonEventArgs e)
    {
        var list = (AssetListView)sender;
        pressedItem = AssetAt(e.OriginalSource);
        var modifiers = Keyboard.Modifiers;
        deferredClick = false;
        pressedAt = e.GetPosition(list);
        if (pressedItem != null && modifiers == ModifierKeys.Shift)
        {
            list.SelectThrough(pressedItem);
            e.Handled = true;
            return;
        }
        if (list == ObjListView && pressedItem != null && e.ClickCount == 2 && modifiers == ModifierKeys.None)
        {
            var pane = panes.Single(p => p.View == PropertiesPane);
            if (pane.Layout.Hidden)
                SetPaneVisible(pane, true);
            pane.FloatingWindow?.Activate();
        }
        deferredClick = pressedItem != null && modifiers == ModifierKeys.None &&
            list.SelectedItems.Count > 1 && list.SelectedItems.Contains(pressedItem);
        if (deferredClick)
        {
            list.CaptureMouse();
            e.Handled = true;
        }
    }

    private void AssetMouseUp(object sender, MouseButtonEventArgs e)
    {
        var list = (ListView)sender;
        if (pressedItem != null && deferredClick)
        {
            list.ReleaseMouseCapture();
            ((AssetListView)list).SelectRange(list.Items.IndexOf(pressedItem), 1);
        }
        pressedItem = null;
    }

    private void AssetMouseMove(object sender, MouseEventArgs e)
    {
        var list = (ListView)sender;
        if (pressedItem == null || e.LeftButton != MouseButtonState.Pressed || !list.SelectedItems.Contains(pressedItem))
            return;
        var delta = e.GetPosition(list) - pressedAt;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var selected = list.SelectedItems.Cast<ShowList>().OrderBy(item => item.Id).ToList();
        var data = new DataObject();
        data.SetData("DatEditor.Asset", list.Name);
        var effects = DragDropEffects.Move;
        if (list == ObjListView && IsModern && ObjectMenu.SelectedIndex == 1)
        {
            effects |= DragDropEffects.Copy;
            data.SetData("DatEditor.SoundItems", selected.Select(row => row.Id).ToArray());
        }
        if (list == SprListView)
        {
            effects = spriteSwapEnabled ? DragDropEffects.Copy | DragDropEffects.Move : DragDropEffects.Copy;
            if (IsLegacy)
                data.SetData(typeof(ShowList), pressedItem);
            else
                data.SetData(typeof(List<ShowList>), selected);
        }
        pressedItem = null;
        list.ReleaseMouseCapture();
        dragList = (AssetListView)list;
        draggedIds = selected.Select(item => item.Id).ToArray();
        try
        {
            DragDrop.DoDragDrop(list, data, effects);
        }
        finally
        {
            ClearOutline();
            dragList = null;
            draggedIds = [];
        }
    }

    private int TargetIndex(ListView list, Point position)
    {
        if (draggedIds.Length == 0 ||
            list.InputHitTest(position) is not DependencyObject hit ||
            ItemsControl.ContainerFromElement(list, hit) is not ListViewItem container ||
            container.Content is not ShowList item)
            return -1;
        if (list == SprListView && (!spriteSwapEnabled || item.Id == 0 || draggedIds[0] == 0))
            return -1;
        int index = list.ItemContainerGenerator.IndexFromContainer(container);
        if (index < 0)
            return -1;
        int available = list.Items.Count - index;
        int visible = Math.Min(available, draggedIds.Length);
        var last = (ShowList)list.Items[index + visible - 1];
        long endId = (long)item.Id + draggedIds.Length - 1;
        if (last.Id != (long)item.Id + visible - 1)
            return -1;
        if (visible < draggedIds.Length &&
            (list != ObjListView || endId > (IsLegacy ? ushort.MaxValue : uint.MaxValue) ||
             list.Items.Count != ObjectGroup.Group.Count))
            return -1;
        return index;
    }

    private void AssetDragOver(object sender, DragEventArgs e)
    {
        if (sender != dragList || dragList == null)
            return;
        e.Handled = true;
        var position = e.GetPosition(dragList);
        double y = position.Y;
        if ((y < 18 || y > dragList.ActualHeight - 18) && Environment.TickCount64 >= nextScroll)
        {
            var scroll = Utils.FindVisualChild<ScrollViewer>(dragList);
            if (y < 18)
                scroll?.LineUp();
            else
                scroll?.LineDown();
            nextScroll = Environment.TickCount64 + 130;
        }
        int index = UpdateOutline(dragList, position);
        e.Effects = index < 0 ? DragDropEffects.None : DragDropEffects.Move;
    }

    private void AssetDragScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // Scrolling can recycle the row under a stationary pointer between DragOver events.
        if (dragList != null && sender == dragList && dragPosition is Point position)
            UpdateOutline(dragList, position);
    }

    private int UpdateOutline(ListView list, Point position)
    {
        dragPosition = position;
        int index = TargetIndex(list, position);
        int limit = index < 0 ? 0 : Math.Min(draggedIds.Length, list.Items.Count - index);
        int count = 0;
        while (count < limit && list.ItemContainerGenerator.ContainerFromIndex(index + count) is ListViewItem row)
        {
            if (count >= outlined.Count || outlined[count].Frame.AdornedElement != row)
            {
                TrimOutline(count);
                if (AdornerLayer.GetAdornerLayer(row) is not { } layer)
                    break;
                var frame = new DropFrame(row) { IsHitTestVisible = false };
                layer.Add(frame);
                outlined.Add((layer, frame));
            }
            count++;
        }
        TrimOutline(count);
        return index;
    }

    private void ClearOutline()
    {
        dragPosition = null;
        TrimOutline(0);
    }

    private void TrimOutline(int count)
    {
        // A recycled row may have left its original adorner layer already.
        while (outlined.Count > count)
        {
            var (layer, frame) = outlined[^1];
            outlined.RemoveAt(outlined.Count - 1);
            layer.Remove(frame);
        }
    }

    private sealed class DropFrame(UIElement row) : Adorner(row)
    {
        protected override void OnRender(DrawingContext drawing)
        {
            var bounds = new Rect(AdornedElement.RenderSize);
            bounds.Inflate(-1, -1);
            drawing.DrawRoundedRectangle(null, new Pen((Brush)FindResource("EditorAccent"), 2), bounds, 3, 3);
        }
    }

    private void AssetDrop(object sender, DragEventArgs e)
    {
        if (sender != dragList || dragList == null)
            return;
        ClearOutline();
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        int index = TargetIndex(dragList, e.GetPosition(dragList));
        if (index < 0)
            return;
        var first = (ShowList)dragList.Items[index];
        var moves = PlanSwap(draggedIds, first.Id);
        if (moves.Count == 0)
            return;
        using var edit = BeginProjectEdit(dragList == ObjListView ? "swap objects" : "swap sprites", objects: dragList == ObjListView);
        if (dragList == ObjListView)
            SwapObjects(moves);
        else if (!SwapSprites(moves))
            return;

        e.Effects = DragDropEffects.Move;
        dragList.SelectRange(index, draggedIds.Length);
        if (dragList == ObjListView && !ReferenceEquals(loadedAppearance, FindAppearance(first.Id)))
            LoadObjectSelection();
        dragList.ScrollIntoView(first);
        RefreshAssetThumbnails();
    }

    // Displaced rows fill the freed IDs in ascending order, excluding overlaps.
    private static Dictionary<uint, uint> PlanSwap(uint[] selected, uint start)
    {
        var targets = Enumerable.Range(0, selected.Length).Select(i => start + (uint)i).ToArray();
        var moves = selected.Zip(targets).Where(pair => pair.First != pair.Second)
            .ToDictionary(pair => pair.First, pair => pair.Second);
        foreach (var (from, to) in targets.Except(selected).Zip(selected.Except(targets)))
            moves.Add(from, to);
        return moves;
    }

    private void SwapObjects(Dictionary<uint, uint> moves)
    {
        var (group, items) = ObjectGroup;
        uint lastId = ((ShowList)ObjListView.Items[ObjListView.Items.Count - 1]).Id;
        uint endId = moves.Keys.Max();
        for (long id = (long)lastId + 1; id <= endId; id++)
            group.Add(CreateVacantObject((uint)id));
        var indices = group.Select((item, index) => (item.Id, index)).Where(pair => moves.ContainsKey(pair.Id))
            .ToDictionary(pair => pair.Id, pair => pair.index);
        var originals = indices.ToDictionary(pair => pair.Key, pair => group[pair.Value]);
        thumbnails.Clear();
        foreach (var (from, to) in moves)
        {
            var item = originals[from].Clone();
            item.Id = to;
            group[indices[to]] = item;
        }
        for (long id = (long)lastId + 1; id <= endId; id++)
            items.Add(new ShowList { Id = (uint)id });
        if (projectEdit != null)
            projectEdit.ObjectMoves = moves;
        foreach (var item in ExportGroup)
            item.Id = moves.GetValueOrDefault(item.Id, item.Id);
        foreach (var change in transparentSheets.Where(change => change.ObjectType == group[0].AppearanceType))
            change.ObjectId = moves.GetValueOrDefault(change.ObjectId, change.ObjectId);
    }
}
