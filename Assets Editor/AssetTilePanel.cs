using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Assets_Editor;

// Only create containers for the rows intersecting the viewport.
public sealed class AssetTilePanel : VirtualizingPanel, IScrollInfo
{
    private int tileWidth = 64;
    private int tileHeight = 82;
    internal int Columns => columns;
    private int columns = 1;
    private int firstIndex;

    // A stuck WPF ItemsPresenter can skip its entire subtree during precompute
    // and rendering. Check from above first, as a direct hit test on the panel
    // recomputes its own bounds and can hide the failure.
    internal AssetTilePanel? EnsurePresenter(ListView list)
    {
        if (!IsVisible || !IsArrangeValid || InternalChildren.Count == 0 ||
            VisualTreeHelper.GetParent(this) is not ItemsPresenter presenter)
            return this;

        var point = new Point(ActualWidth / columns / 2, Math.Min(ActualHeight, tileHeight) / 2);
        if (VisualTreeHelper.HitTest(presenter, TranslatePoint(point, presenter)) != null ||
            VisualTreeHelper.HitTest(this, point) == null)
            return this;

        // The panel has a tile at this point, but its presenter cannot reach it.
        // Recreate the visual tree without replacing the collection or selection.
        double offset = VerticalOffset;
        list.SetCurrentValue(Control.TemplateProperty, null);
        list.InvalidateProperty(Control.TemplateProperty);
        list.UpdateLayout();
        var restored = Utils.FindVisualChild<AssetTilePanel>(list);
        if (restored != null)
        {
            restored.SetVerticalOffset(offset);
            list.UpdateLayout();
        }
        return restored;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var owner = ItemsControl.GetItemsOwner(this);
        int count = owner.Items.Count;
        int previousHeight = tileHeight;
        int previousFirst = (int)(VerticalOffset / tileHeight) * columns;
        var list = (AssetListView)owner;
        tileWidth = list.PreviewSize + 8;
        tileHeight = tileWidth + 18;
        ViewportWidth = double.IsFinite(availableSize.Width) ? availableSize.Width : tileWidth;
        ViewportHeight = double.IsFinite(availableSize.Height) ? availableSize.Height : tileHeight;
        int newColumns = Math.Max(1, (int)ViewportWidth / tileWidth);
        if (newColumns != columns || tileHeight != previousHeight)
            VerticalOffset = previousFirst / newColumns * tileHeight;
        columns = newColumns;
        ExtentHeight = Math.Ceiling((double)count / columns) * tileHeight;
        VerticalOffset = Math.Clamp(VerticalOffset, 0, Math.Max(0, ExtentHeight - ViewportHeight));
        ScrollOwner?.InvalidateScrollInfo();

        firstIndex = (int)(VerticalOffset / tileHeight) * columns;
        int end = Math.Min(count, (int)Math.Ceiling((VerticalOffset + ViewportHeight) / tileHeight) * columns);
        var children = InternalChildren;
        var generator = ItemContainerGenerator;
        var recycler = GetVirtualizationMode(owner) == VirtualizationMode.Recycling
            ? generator as IRecyclingItemContainerGenerator : null;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            int index = generator.IndexFromGeneratorPosition(position);
            if (index >= firstIndex && index < end)
                continue;
            if (recycler != null)
                recycler.Recycle(position, 1);
            else
                generator.Remove(position, 1);
            RemoveInternalChildRange(i, 1);
        }

        var start = generator.GeneratorPositionFromIndex(firstIndex);
        using (generator.StartAt(start, GeneratorDirection.Forward, true))
        {
            for (int index = firstIndex; index < end; index++)
            {
                var child = (UIElement)generator.GenerateNext(out _);
                // Recycled containers also need to be reattached and prepared for their new item.
                if (index - firstIndex >= children.Count || children[index - firstIndex] != child)
                {
                    InsertInternalChild(index - firstIndex, child);
                    generator.PrepareItemContainer(child);
                }
                child.Measure(new Size(ViewportWidth / columns, tileHeight));
            }
        }
        return new Size(ViewportWidth, ViewportHeight);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double width = size.Width / columns;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int index = firstIndex + i;
            InternalChildren[i].Arrange(new Rect(index % columns * width,
                index / columns * tileHeight - VerticalOffset, width, tileHeight));
        }
        return size;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        if (args.ItemUICount > 0)
        {
            var position = args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Move
                ? args.OldPosition : args.Position;
            RemoveInternalChildRange(position.Index, args.ItemUICount);
        }
        InvalidateMeasure();
    }

    protected override void BringIndexIntoView(int index)
    {
        double top = index / columns * tileHeight;
        if (top < VerticalOffset)
            SetVerticalOffset(top);
        else if (top + tileHeight > VerticalOffset + ViewportHeight)
            SetVerticalOffset(top + tileHeight - ViewportHeight);
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        var item = ItemsControl.ContainerFromElement(ItemsControl.GetItemsOwner(this), visual);
        int index = item is UIElement child ? InternalChildren.IndexOf(child) : -1;
        if (index >= 0)
            BringIndexIntoView(firstIndex + index);
        return rectangle;
    }

    public void SetVerticalOffset(double offset)
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, ExtentHeight - ViewportHeight));
        if (offset == VerticalOffset)
            return;
        VerticalOffset = offset;
        InvalidateMeasure();
        ScrollOwner?.InvalidateScrollInfo();
    }

    public ScrollViewer ScrollOwner { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public double ExtentWidth => ViewportWidth;
    public double ExtentHeight { get; private set; }
    public double ViewportWidth { get; private set; }
    public double ViewportHeight { get; private set; }
    public double VerticalOffset { get; private set; }
    public double HorizontalOffset => 0;
    public void LineUp() => SetVerticalOffset(VerticalOffset - tileHeight);
    public void LineDown() => SetVerticalOffset(VerticalOffset + tileHeight);
    public void PageUp() => SetVerticalOffset(VerticalOffset - ViewportHeight);
    public void PageDown() => SetVerticalOffset(VerticalOffset + ViewportHeight);
    public void MouseWheelUp() => LineUp();
    public void MouseWheelDown() => LineDown();
    public void SetHorizontalOffset(double offset) { }
    public void LineLeft() { }
    public void LineRight() { }
    public void PageLeft() { }
    public void PageRight() { }
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
}
