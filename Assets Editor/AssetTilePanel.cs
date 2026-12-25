using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Assets_Editor;

// Only create containers for the rows intersecting the viewport.
public sealed class AssetTilePanel : VirtualizingPanel, IScrollInfo
{
    private const int TileWidth = 64;
    private const int TileHeight = 78;
    private int columns = 1;
    private int firstIndex;

    protected override Size MeasureOverride(Size availableSize)
    {
        var owner = ItemsControl.GetItemsOwner(this);
        int count = owner.Items.Count;
        ViewportWidth = double.IsFinite(availableSize.Width) ? availableSize.Width : TileWidth;
        ViewportHeight = double.IsFinite(availableSize.Height) ? availableSize.Height : TileHeight;
        columns = Math.Max(1, (int)ViewportWidth / TileWidth);
        ExtentHeight = Math.Ceiling((double)count / columns) * TileHeight;
        VerticalOffset = Math.Clamp(VerticalOffset, 0, Math.Max(0, ExtentHeight - ViewportHeight));
        ScrollOwner?.InvalidateScrollInfo();

        firstIndex = (int)(VerticalOffset / TileHeight) * columns;
        int end = Math.Min(count, (int)Math.Ceiling((VerticalOffset + ViewportHeight) / TileHeight) * columns);
        var children = InternalChildren;
        var generator = ItemContainerGenerator;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            int index = generator.IndexFromGeneratorPosition(position);
            if (index >= firstIndex && index < end)
                continue;
            generator.Remove(position, 1);
            RemoveInternalChildRange(i, 1);
        }

        var start = generator.GeneratorPositionFromIndex(firstIndex);
        using (generator.StartAt(start, GeneratorDirection.Forward, true))
        {
            for (int index = firstIndex; index < end; index++)
            {
                var child = (UIElement)generator.GenerateNext(out bool created);
                if (created)
                {
                    InsertInternalChild(index - firstIndex, child);
                    generator.PrepareItemContainer(child);
                }
                child.Measure(new Size(ViewportWidth / columns, TileHeight));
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
                index / columns * TileHeight - VerticalOffset, width, TileHeight));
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
        double top = index / columns * TileHeight;
        if (top < VerticalOffset)
            SetVerticalOffset(top);
        else if (top + TileHeight > VerticalOffset + ViewportHeight)
            SetVerticalOffset(top + TileHeight - ViewportHeight);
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
    public void LineUp() => SetVerticalOffset(VerticalOffset - TileHeight);
    public void LineDown() => SetVerticalOffset(VerticalOffset + TileHeight);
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
