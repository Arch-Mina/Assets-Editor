using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Assets_Editor;

public partial class DatEditor
{
    private Point texturePanStart;
    private Vector texturePanOffset;
    private readonly DispatcherTimer elevationPreviewTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private void ElevationPreviewChanged(object sender, RoutedEventArgs e)
    {
        elevationPreviewTimer.Stop();
        DrawBounds();
    }

    private void UpdateElevationPreview(bool editingValue)
    {
        elevationPreviewTimer.Stop();
        if (editingValue && ShowElevation.IsChecked != true)
            elevationPreviewTimer.Start();
        DrawBounds();
    }

    private void StopTemporaryElevationPreview()
    {
        if (!elevationPreviewTimer.IsEnabled)
            return;
        elevationPreviewTimer.Stop();
        ElevationPreview.Visibility = Visibility.Collapsed;
    }

    private void PositionElevationPreview(double width, double height, double extraWidth, double extraHeight)
    {
        bool temporary = elevationPreviewTimer.IsEnabled;
        if (!temporary && (ShowElevation.IsChecked != true || A_FlagHeight.IsChecked != true))
        {
            ElevationPreview.Visibility = Visibility.Collapsed;
            return;
        }

        // The bottom-right tile anchors the object before its own Shift is applied.
        int offset = A_FlagElevation.Value ?? 0;
        double x = width - 32;
        double y = height - 32;
        ElevationPreview.Width = width + 2 * offset;
        ElevationPreview.Height = height + 2 * offset;
        ElevationPreview.Margin = new Thickness(0, 0, extraWidth, extraHeight);
        Canvas.SetLeft(ElevationOrigin, x + offset);
        Canvas.SetTop(ElevationOrigin, y + offset);
        Canvas.SetLeft(ElevationMarker, x);
        Canvas.SetTop(ElevationMarker, y);
        ElevationPreview.Visibility = Visibility.Visible;
    }

    private void TextureSurface_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || TexturePreview.Source == null || !TextureSurface.CaptureMouse())
            return;

        texturePanStart = e.GetPosition(TextureScroller);
        texturePanOffset = new Vector(TextureScroller.HorizontalOffset, TextureScroller.VerticalOffset);
        TextureSurface.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    private void TextureSurface_MouseMove(object sender, MouseEventArgs e)
    {
        if (!TextureSurface.IsMouseCaptured || e.MiddleButton != MouseButtonState.Pressed)
            return;

        Vector offset = texturePanOffset + (texturePanStart - e.GetPosition(TextureScroller));
        TextureScroller.ScrollToHorizontalOffset(offset.X);
        TextureScroller.ScrollToVerticalOffset(offset.Y);
        e.Handled = true;
    }

    private void TextureSurface_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !TextureSurface.IsMouseCaptured)
            return;

        TextureSurface.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void TextureSurface_LostMouseCapture(object sender, MouseEventArgs e)
    {
        TextureSurface.Cursor = null;
    }

    private void TextureSurface_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || TexturePreview.Source == null)
            return;

        e.Handled = true;
        Point pixel = e.GetPosition(TexturePreview);
        Point cursor = e.GetPosition(TextureScroller);
        double steps = e.Delta / (double)Mouse.MouseWheelDeltaForOneLine;
        ZoomSlider.Value += steps * 2 * ZoomSlider.TickFrequency;
        TextureScroller.UpdateLayout();

        // Account for centering and scrollbars appearing as the texture grows.
        Vector shift = TexturePreview.TranslatePoint(pixel, TextureScroller) - cursor;
        TextureScroller.ScrollToHorizontalOffset(TextureScroller.HorizontalOffset + shift.X);
        TextureScroller.ScrollToVerticalOffset(TextureScroller.VerticalOffset + shift.Y);
    }

    private void DrawTexturePreview()
    {
        var grid = SpriteViewerGrid;
        int tilesX = IsLegacy ? (int)CurrentSpriteInfo.PatternWidth : 1;
        int tilesY = IsLegacy ? (int)CurrentSpriteInfo.PatternHeight : 1;
        int columns = previewColumns / tilesX;
        int rows = previewRows / tilesY;
        if (grid.Children.Count != columns * rows * tilesX * tilesY)
        {
            ElevationPreview.Visibility = Visibility.Collapsed;
            TexturePreview.Source = null;
            return;
        }

        bool compact = RepeatTextureCompact.IsChecked == true;
        bool clipPatterns = compact || ShowBoundingBox.IsChecked == true || ShowBoundingSquare.IsChecked == true;
        var visible = new Dictionary<BitmapSource, Int32Rect>();
        var regions = new Rect[rows, columns];
        var widths = new double[columns];
        var heights = new double[rows];
        double extraWidth = 0, extraHeight = 0;

        Image Tile(int row, int column, int x, int y) =>
            (Image)grid.Children[(row * tilesY + y) * previewColumns + column * tilesX + x];

        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                var first = Tile(row, column, 0, 0);
                var size = new Size(first.Width, first.Height);
                var region = new Rect(0, 0, size.Width * tilesX, size.Height * tilesY);
                if (compact)
                {
                    // Keep the map tile alignment, including transparent pixels inside occupied tiles.
                    region = Rect.Empty;
                    for (int y = 0; y < tilesY; y++)
                    {
                        for (int x = 0; x < tilesX; x++)
                        {
                            var source = (BitmapSource)Tile(row, column, x, y).Source;
                            if (!visible.TryGetValue(source, out var pixels))
                                visible[source] = pixels = VisiblePixels(source, ignoreMagenta: false);
                            if (pixels.IsEmpty)
                                continue;
                            int left = pixels.X / 32 * 32;
                            int top = pixels.Y / 32 * 32;
                            int right = (pixels.X + pixels.Width + 31) / 32 * 32;
                            int bottom = (pixels.Y + pixels.Height + 31) / 32 * 32;
                            region.Union(new Rect(x * size.Width + left, y * size.Height + top,
                                right - left, bottom - top));
                        }
                    }
                    if (region.IsEmpty)
                        region = new Rect(0, 0, 32, 32);
                    // A variant can extend beyond the last 32px cell of the pattern.
                    extraWidth = Math.Max(extraWidth, region.Width - (columns - column) * 32);
                    extraHeight = Math.Max(extraHeight, region.Height - (rows - row) * 32);
                }
                regions[row, column] = region;
                // Compact spacing applies to individual pattern variants, not to the whole pattern.
                widths[column] = compact ? 32 : Math.Max(widths[column], region.Width);
                heights[row] = compact ? 32 : Math.Max(heights[row], region.Height);
            }
        }

        var drawing = new DrawingGroup();
        var gridLines = new GeometryGroup();
        double width = 0, height = 0;
        using (var context = drawing.Open())
        {
            void Outline(double x, double y, double w, double h, Brush brush)
            {
                if (w > 0 && h > 0)
                    context.DrawRectangle(null, new Pen(brush, 1), new Rect(x, y, w, h));
            }

            for (int row = 0; row < rows; row++)
            {
                width = 0;
                for (int column = 0; column < columns; column++)
                {
                    var region = regions[row, column];
                    var first = Tile(row, column, 0, 0);
                    var size = new Size(first.Width, first.Height);
                    var origin = new Point(width - region.X, height - region.Y);
                    var clip = new Rect(width, height, region.Width, region.Height);
                    var cell = new Rect(width, height, widths[column], heights[row]);
                    if (clipPatterns)
                        context.PushClip(new RectangleGeometry(clip));
                    for (int y = 0; y < tilesY; y++)
                    {
                        for (int x = 0; x < tilesX; x++)
                        {
                            var rect = new Rect(origin.X + x * size.Width, origin.Y + y * size.Height,
                                size.Width, size.Height);
                            var tile = Tile(row, column, x, y);
                            context.DrawImage(tile.Source, rect);
                            // Only the central pattern's cells accept drops, even when artwork overlaps.
                            var visibleRect = Rect.Intersect(rect, cell);
                            tile.IsHitTestVisible = visibleRect.Width > 0 && visibleRect.Height > 0;
                            if (!tile.IsHitTestVisible)
                                continue;

                            Canvas.SetLeft(tile, rect.X);
                            Canvas.SetTop(tile, rect.Y);
                            tile.Clip = visibleRect == rect ? null : new RectangleGeometry(
                                new Rect(visibleRect.X - rect.X, visibleRect.Y - rect.Y, visibleRect.Width, visibleRect.Height));
                            if (ShowTextureGrid.IsChecked == true)
                            {
                                visibleRect.Inflate(-0.5, -0.5);
                                gridLines.Children.Add(new RectangleGeometry(visibleRect));
                            }
                        }
                    }
                    DrawPatternBounds(row, column, new Rect(origin, new Size(size.Width * tilesX, size.Height * tilesY)), Outline);
                    if (clipPatterns)
                        context.Pop();
                    width += widths[column];
                }
                height += heights[row];
            }
            context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width + extraWidth, height + extraHeight));
        }
        // Keep the grid at the tile origin. The sprite, bounds and drop targets move together.
        int shiftX = A_FlagShift.IsChecked == true ? A_FlagShiftX.Value ?? 0 : 0;
        int shiftY = A_FlagShift.IsChecked == true ? A_FlagShiftY.Value ?? 0 : 0;
        if (A_FlagShift.IsChecked == true && IsLegacy && loadedVersion.GetFlagInfo("Displaced")?.Version == 1)
            shiftX = shiftY = 8;
        int paddingX = Math.Abs(shiftX);
        int paddingY = Math.Abs(shiftY);
        drawing.Freeze();
        bool repeat = RepeatTexture.IsChecked == true || RepeatTextureCompact.IsChecked == true;
        grid.Width = width;
        grid.Height = height;
        PositionElevationPreview(width, height, extraWidth, extraHeight);
        grid.Margin = new Thickness(paddingX - shiftX, paddingY - shiftY,
            extraWidth + paddingX + shiftX, extraHeight + paddingY + shiftY);
        if (repeat || ShowTextureGrid.IsChecked == true || shiftX != 0 || shiftY != 0)
        {
            var repeated = new DrawingGroup();
            using (var context = repeated.Open())
            {
                context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0,
                    width * (repeat ? 3 : 1) + extraWidth + 2 * paddingX,
                    height * (repeat ? 3 : 1) + extraHeight + 2 * paddingY));
                context.PushTransform(new TranslateTransform(paddingX - shiftX, paddingY - shiftY));
                if (repeat)
                {
                    for (int y = 0; y < 3; y++)
                    {
                        for (int x = 0; x < 3; x++)
                        {
                            if (x == 1 && y == 1)
                                continue;
                            context.PushTransform(new TranslateTransform(x * width, y * height));
                            context.DrawDrawing(drawing);
                            context.Pop();
                        }
                    }
                    context.PushTransform(new TranslateTransform(width, height));
                }
                context.DrawDrawing(drawing);
                if (repeat)
                    context.Pop();
                context.Pop();
                if (ShowTextureGrid.IsChecked == true)
                {
                    context.PushTransform(new TranslateTransform(paddingX + (repeat ? width : 0),
                        paddingY + (repeat ? height : 0)));
                    var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 0, 220, 255)), 1);
                    context.DrawGeometry(null, gridPen, gridLines);
                    context.Pop();
                }
            }
            drawing = repeated;
        }
        // Scale the whole texture once, so adjacent sprites share the same pixel boundaries.
        var bounds = drawing.Bounds;
        if (bounds.Width * bounds.Height > 16 * 1024 * 1024 || bounds.Width > 8192 || bounds.Height > 8192)
        {
            TexturePreview.Source = new DrawingImage(drawing);
            return;
        }

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        using (var context = visual.RenderOpen())
            context.DrawDrawing(drawing);
        var bitmap = new RenderTargetBitmap((int)bounds.Width, (int)bounds.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        TexturePreview.Source = bitmap;
    }
}
