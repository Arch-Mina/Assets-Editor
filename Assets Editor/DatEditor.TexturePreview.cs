using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Assets_Editor;

public partial class DatEditor
{
    private void DrawTexturePreview()
    {
        var grid = SpriteViewerGrid;
        int tilesX = IsLegacy ? (int)CurrentSpriteInfo.PatternWidth : 1;
        int tilesY = IsLegacy ? (int)CurrentSpriteInfo.PatternHeight : 1;
        int columns = grid.ColumnDefinitions.Count / tilesX;
        int rows = grid.RowDefinitions.Count / tilesY;
        if (grid.Children.Count != columns * rows * tilesX * tilesY)
        {
            TexturePreview.Source = null;
            return;
        }

        bool compact = TextureRepeat.SelectedIndex == 2;
        bool clipPatterns = compact || ShowBoundingBox.IsChecked == true || ShowBoundingSquare.IsChecked == true;
        var visible = new Dictionary<BitmapSource, Int32Rect>();
        var regions = new Rect[rows, columns];
        var widths = new double[columns];
        var heights = new double[rows];

        Image Tile(int row, int column, int x, int y) =>
            (Image)grid.Children[(row * tilesY + y) * grid.ColumnDefinitions.Count + column * tilesX + x];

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
                }
                regions[row, column] = region;
                widths[column] = Math.Max(widths[column], region.Width);
                heights[row] = Math.Max(heights[row], region.Height);
            }
        }

        var drawing = new DrawingGroup();
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 0, 220, 255)), 1);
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
                    if (clipPatterns)
                        context.PushClip(new RectangleGeometry(clip));
                    for (int y = 0; y < tilesY; y++)
                    {
                        for (int x = 0; x < tilesX; x++)
                        {
                            var rect = new Rect(origin.X + x * size.Width, origin.Y + y * size.Height,
                                size.Width, size.Height);
                            context.DrawImage(Tile(row, column, x, y).Source, rect);
                            if (ShowTextureGrid.IsChecked == true)
                            {
                                rect.Intersect(clip);
                                if (!rect.IsEmpty)
                                {
                                    rect.Inflate(-0.5, -0.5);
                                    context.DrawRectangle(null, gridPen, rect);
                                }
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
            context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
        }
        drawing.Freeze();
        if (TextureRepeat.SelectedIndex > 0)
        {
            var repeated = new DrawingGroup();
            using (var context = repeated.Open())
            {
                for (int y = 0; y < 3; y++)
                {
                    for (int x = 0; x < 3; x++)
                    {
                        context.PushTransform(new TranslateTransform(x * width, y * height));
                        context.DrawDrawing(drawing);
                        context.Pop();
                    }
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
