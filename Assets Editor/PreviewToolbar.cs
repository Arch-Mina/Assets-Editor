using System;
using System.Windows;
using System.Windows.Controls;

namespace Assets_Editor;

// Left and right controls share the space around the centered control.
public sealed class PreviewToolbar : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        return Layout(availableSize.Width, false);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, true);
        return finalSize;
    }

    private Size Layout(double width, bool arrange)
    {
        var left = InternalChildren[0].DesiredSize;
        var center = InternalChildren[1].DesiredSize;
        var right = InternalChildren[2].DesiredSize;
        double total = left.Width + center.Width + right.Width;
        if (!arrange)
            width = Math.Min(width, center.Width + 2 * Math.Max(left.Width, right.Width));
        bool wrapRight = total > width;
        bool wrapCenter = left.Width + center.Width > width;
        double firstHeight = wrapCenter ? left.Height : Math.Max(left.Height, center.Height);
        if (!wrapRight)
            firstHeight = Math.Max(firstHeight, right.Height);

        double centerX = Math.Max(0, (width - center.Width) / 2);
        if (!wrapCenter)
            centerX = Math.Max(left.Width, Math.Min(centerX, width - center.Width - (wrapRight ? 0 : right.Width)));

        double rightY = wrapRight ? firstHeight + (wrapCenter ? center.Height : 0) : 0;
        if (arrange)
        {
            InternalChildren[0].Arrange(new Rect(0, 0, left.Width, firstHeight));
            InternalChildren[1].Arrange(new Rect(centerX, wrapCenter ? firstHeight : 0,
                center.Width, wrapCenter ? center.Height : firstHeight));
            InternalChildren[2].Arrange(new Rect(Math.Max(0, width - right.Width), rightY,
                right.Width, wrapRight ? right.Height : firstHeight));
        }

        double height = wrapRight ? rightY + right.Height : firstHeight;
        return new Size(width, height);
    }
}
