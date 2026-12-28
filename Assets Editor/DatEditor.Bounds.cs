using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public partial class DatEditor
{
    private uint SquareSize(SpriteInfo info) => IsLegacy ? info.PatternSize : info.BoundingSquare;

    private bool HasMissileDirections(SpriteInfo info) => ObjectMenu.SelectedIndex == 3 &&
        (IsLegacy ? info.PatternX == 3 && info.PatternY == 3 : info.PatternWidth == 3 && info.PatternHeight == 3);

    private static int MissileDirection(int slot) => slot switch
    {
        1 or 7 => 0,
        3 or 5 => 1,
        4 => -1,
        _ => 2
    };

    private void LoadBounds(SpriteInfo info)
    {
        A_SprBounding.Value = (int)SquareSize(info);
        BoundingBoxList.Clear();
        foreach (var box in info.BoundingBoxPerDirection)
            BoundingBoxList.Add(box.Clone());
        BoxPerDirection.ItemsSource = BoundingBoxList;
    }

    private void SaveBoundsTable(SpriteInfo info)
    {
        int limit = HasMissileDirections(info) ? 3 : 4;
        while (BoundingBoxList.Count > limit)
            BoundingBoxList.RemoveAt(BoundingBoxList.Count - 1);
        info.BoundingBoxPerDirection.Clear();
        foreach (var box in BoundingBoxList)
            info.BoundingBoxPerDirection.Add(box.Clone());
        DrawBounds();
        RecordDraft("bounding box");
    }

    private bool CommitBoundsTable()
    {
        if (!BoxPerDirection.CommitEdit(DataGridEditingUnit.Cell, true) ||
            !BoxPerDirection.CommitEdit(DataGridEditingUnit.Row, true))
            return false;
        if (!CurrentSpriteInfo.BoundingBoxPerDirection.SequenceEqual(BoundingBoxList))
            SaveBoundsTable(CurrentSpriteInfo);
        return true;
    }

    private void BoundsPreviewChanged(object sender, RoutedEventArgs e) => DrawBounds();

    private void DrawBounds()
    {
        if (TexturePreview == null)
            return;
        if (!isObjectLoaded || SpriteViewerGrid.Children.Count == 0)
        {
            ElevationPreview.Visibility = Visibility.Collapsed;
            TexturePreview.Source = null;
            return;
        }
        DrawTexturePreview();
    }

    private void DrawPatternBounds(int row, int column, Rect pattern, Action<double, double, double, double, Brush> outline)
    {
        var info = CurrentSpriteInfo;
        int direction = HasMissileDirections(info) ? MissileDirection(row * 3 + column)
            : IsOutfitsMenuOpened() ? CurrentSprDir : 0;
        if (direction < 0)
            return;
        var boxes = info.BoundingBoxPerDirection;
        if (ShowBoundingBox.IsChecked == true && boxes.Count > 0)
        {
            var box = boxes[Math.Min(direction, boxes.Count - 1)];
            outline(pattern.X + box.X, pattern.Y + box.Y, box.Width, box.Height, Brushes.Lime);
        }
        if (ShowBoundingSquare.IsChecked == true)
        {
            double size = SquareSize(info);
            outline(pattern.Right - size, pattern.Bottom - size, size, size, Brushes.Orange);
        }
    }

    private void AutoDetectBounds_Click(object sender, RoutedEventArgs e)
    {
        if (!isObjectLoaded || !CommitBoundsTable())
            return;
        var draft = CurrentObjectAppearance.Clone();
        if (!TryDetectBounds([draft]))
            return;
        for (int i = 0; i < draft.FrameGroup.Count; i++)
            CurrentObjectAppearance.FrameGroup[i].SpriteInfo = draft.FrameGroup[i].SpriteInfo;
        isObjectLoaded = false;
        LoadBounds(CurrentSpriteInfo);
        isObjectLoaded = true;
        DrawBounds();
        RecordDraft("auto-detect bounds");
    }

    private void DetectSelectedBounds()
    {
        var (group, _) = ObjectGroup;
        var ids = ObjListView.SelectedItems.Cast<ShowList>().Select(item => item.Id).ToHashSet();
        var indices = Enumerable.Range(0, group.Count)
            .Where(i => ids.Contains(group[i].Id) && group[i].FrameGroup.Count > 0).ToArray();
        if (indices.Length == 0)
            return;
        if (hasPropertyChanges && loadedAppearance != null && ids.Contains(loadedAppearance.Id))
        {
            StatusBar.ShowMessage("Save the current object before detecting bounds.");
            return;
        }
        var copies = indices.Select(i => group[i].Clone()).ToArray();
        if (!TryDetectBounds(copies))
            return;

        using var edit = BeginProjectEdit("auto-detect bounds");
        for (int i = 0; i < copies.Length; i++)
        {
            if (!copies[i].Equals(group[indices[i]]))
                group[indices[i]] = copies[i];
        }
        if (loadedAppearance != null && ids.Contains(loadedAppearance.Id) &&
            !ReferenceEquals(FindAppearance(loadedAppearance.Id), loadedAppearance))
            LoadObjectSelection();
    }

    private bool TryDetectBounds(IEnumerable<Appearance> appearances)
    {
        var cache = new Dictionary<uint, (Int32Rect Bounds, int Width, int Height)>();
        try
        {
            foreach (var appearance in appearances)
                foreach (var group in appearance.FrameGroup)
                    DetectGroupBounds(group.SpriteInfo, cache);
            StatusBar.ShowMessage("Bounding box and square detected.");
            return true;
        }
        catch (Exception ex)
        {
            StatusBar.ShowMessage($"Unable to detect bounds. {ex.Message}");
            return false;
        }
    }

    private void DetectGroupBounds(SpriteInfo info, Dictionary<uint, (Int32Rect Bounds, int Width, int Height)> cache)
    {
        int columns = IsLegacy ? (int)info.PatternWidth : 1;
        int rows = IsLegacy ? (int)info.PatternHeight : 1;
        int layers = (int)(IsLegacy ? info.PatternLayers : info.Layers);
        int patterns = (int)(IsLegacy ? info.PatternX : info.PatternWidth);
        if (columns <= 0 || rows <= 0 || layers <= 0 || patterns <= 0)
            throw new InvalidOperationException("Invalid sprite dimensions.");

        bool missile = HasMissileDirections(info);
        int directions = missile ? 3 : IsOutfitsMenuOpened() ? Math.Min(4, patterns) : 1;
        var bounds = new Int32Rect[directions];
        int width = columns * 32;
        int height = rows * 32;
        int tileCount = columns * rows;
        for (int index = 0; index < info.SpriteId.Count; index++)
        {
            int pattern = index / tileCount / layers;
            int direction = missile ? MissileDirection(pattern % 9) : directions == 1 ? 0 : pattern % patterns;
            if (direction < 0)
                continue;
            uint id = info.SpriteId[index];
            if (id == EmptyDraftSlot || (IsLegacy && id == 0))
                continue;
            if (!cache.TryGetValue(id, out var sprite))
            {
                var image = IsModern && MainWindow.SprLists.TryGetValue((int)id, out var stream) && stream == null
                    ? ReadSheetSprite(id) : Utils.ToPreviewSource(GetPreviewSpriteStream(id));
                if (image == null)
                    throw new InvalidOperationException($"Missing sprite {id}.");
                sprite = (VisiblePixels(image), image.PixelWidth, image.PixelHeight);
                cache[id] = sprite;
            }
            if (IsModern)
            {
                width = Math.Max(width, sprite.Width);
                height = Math.Max(height, sprite.Height);
            }
            var rect = sprite.Bounds;
            if (rect.IsEmpty)
                continue;
            // Legacy tiles run from the bottom right, before layers and pattern coordinates.
            int tile = index % tileCount;
            rect.X += (columns - 1 - tile % columns) * 32;
            rect.Y += (rows - 1 - tile / columns) * 32;
            if (direction >= directions)
                direction = 0;
            var previous = bounds[direction];
            if (!previous.IsEmpty)
            {
                int x = Math.Min(previous.X, rect.X);
                int y = Math.Min(previous.Y, rect.Y);
                rect = new Int32Rect(x, y, Math.Max(previous.X + previous.Width, rect.X + rect.Width) - x,
                    Math.Max(previous.Y + previous.Height, rect.Y + rect.Height) - y);
            }
            bounds[direction] = rect;
        }

        info.BoundingBoxPerDirection.Clear();
        int square = 0;
        foreach (var rect in bounds)
        {
            info.BoundingBoxPerDirection.Add(new Box
            {
                X = (uint)rect.X, Y = (uint)rect.Y, Width = (uint)rect.Width, Height = (uint)rect.Height
            });
            // A 64px texture starting at (23, 40) has a 24px square at the bottom right.
            if (!rect.IsEmpty)
                square = Math.Max(square, Math.Min(width - rect.X, height - rect.Y));
        }
        if (IsLegacy)
            info.PatternSize = (uint)Math.Clamp(square, 1, byte.MaxValue);
        else if (square > 0)
            info.BoundingSquare = (uint)square;
        else
            info.ClearBoundingSquare();
    }

    private static Int32Rect VisiblePixels(BitmapSource image, bool ignoreMagenta = true)
    {
        int width = image.PixelWidth;
        int height = image.PixelHeight;
        var pixels = new byte[width * height * 4];
        image.CopyPixels(pixels, width * 4, 0);
        int left = width, top = height, right = -1, bottom = -1;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = (y * width + x) * 4;
                if (pixels[offset + 3] == 0 ||
                    (ignoreMagenta && pixels[offset] == 255 && pixels[offset + 1] == 0 && pixels[offset + 2] == 255))
                    continue;
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = y;
            }
        }
        return right < 0 ? Int32Rect.Empty : new Int32Rect(left, top, right - left + 1, bottom - top + 1);
    }
}
