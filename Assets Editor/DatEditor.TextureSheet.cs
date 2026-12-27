using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Tibia.Protobuf.Appearances;
using Catalog = Assets_Editor.MainWindow.Catalog;

namespace Assets_Editor;

public partial class DatEditor
{
    private sealed record TextureLayout(int Width, int Height, int TileWidth, int TileHeight,
        int TilesX, int TilesY, int Columns, int PatternY, int Frames, uint[] Ids)
    {
        // OTS Creator uses the linear texture index, then reverses legacy tiles on both axes.
        public Int32Rect Position(int slot)
        {
            int texture = slot / (TilesX * TilesY);
            int x = texture % Columns * TilesX + TilesX - 1 - slot % TilesX;
            int y = texture / Columns * TilesY + TilesY - 1 - slot / TilesX % TilesY;
            return new Int32Rect(x * TileWidth, y * TileHeight, TileWidth, TileHeight);
        }
    }

    private TextureLayout GetTextureLayout(SpriteInfo info)
    {
        int tilesX = IsLegacy ? (int)info.PatternWidth : 1;
        int tilesY = IsLegacy ? (int)info.PatternHeight : 1;
        int x = (int)(IsLegacy ? info.PatternX : info.PatternWidth);
        int y = (int)(IsLegacy ? info.PatternY : info.PatternHeight);
        int z = (int)(IsLegacy ? info.PatternZ : info.PatternDepth);
        int layers = (int)(IsLegacy ? info.PatternLayers : info.Layers);
        int frames = ThumbnailFrameCount(info);
        if (new[] { tilesX, tilesY, x, y, z, layers, frames }.Any(n => n <= 0))
            throw new InvalidDataException("Invalid texture dimensions.");
        int columns = checked(z * x * layers);
        if (checked(columns * y * frames * tilesX * tilesY) != info.SpriteId.Count)
            throw new InvalidDataException("Incomplete sprite layout.");
        var size = new System.Drawing.Size(32, 32);
        if (IsModern)
        {
            var types = info.SpriteId.Distinct().Select(id => id == EmptyDraftSlot ? 0 : GetSheetData(id)?.SpriteType
                ?? throw new InvalidDataException($"Missing sprite {id}.")).Distinct().ToArray();
            if (types.Length != 1) throw new InvalidDataException("The group contains different sprite sizes.");
            size = SpriteSizes[types[0]];
        }
        int width = checked(columns * tilesX * size.Width);
        int height = checked(frames * y * tilesY * size.Height);
        if ((long)width * height > 64000000) throw new InvalidDataException("Spritesheet exceeds 64 megapixels.");
        return new TextureLayout(width, height, size.Width, size.Height, tilesX, tilesY, columns, y, frames, info.SpriteId.ToArray());
    }

    private TextureLayout[] TextureGroups(Appearance obj)
    {
        var current = GetTextureLayout(obj.FrameGroup[CurrentGroupIndex].SpriteInfo);
        if (obj.FrameGroup.Count != 2) return [current];
        var other = GetTextureLayout(obj.FrameGroup[1 - CurrentGroupIndex].SpriteInfo);
        var a = obj.FrameGroup[0].SpriteInfo;
        var b = obj.FrameGroup[1].SpriteInfo;
        if (a.PatternWidth != b.PatternWidth || a.PatternHeight != b.PatternHeight ||
            a.PatternDepth != b.PatternDepth || a.Layers != b.Layers || a.PatternLayers != b.PatternLayers ||
            a.PatternX != b.PatternX || a.PatternY != b.PatternY || a.PatternZ != b.PatternZ) return [current];
        if (current with { Height = 0, Frames = 0, Ids = null } != other with { Height = 0, Frames = 0, Ids = null } ||
            current.Frames + other.Frames > 255) return [current];
        return CurrentGroupIndex == 0 ? [current, other] : [other, current];
    }

    private byte[] TexturePixels(uint id, TextureLayout layout)
    {
        var bytes = new byte[layout.TileWidth * layout.TileHeight * 4];
        if (id == EmptyDraftSlot || (IsLegacy && id == 0)) return bytes;
        if (id > int.MaxValue || !MainWindow.SprLists.ContainsKey((int)id))
            throw new InvalidDataException($"Missing sprite {id}.");
        var image = IsModern ? ReadSceneSprite(id) : Utils.ToPreviewSource(GetPreviewSpriteStream(id));
        if (image == null || image.PixelWidth != layout.TileWidth || image.PixelHeight != layout.TileHeight)
            throw new InvalidDataException($"Invalid sprite {id}.");
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(bytes, layout.TileWidth * 4, 0);
        return bytes;
    }

    private void ExportTextureSheet_Click(object sender, RoutedEventArgs e)
    {
        if (!isObjectLoaded) return;
        try
        {
            var groups = TextureGroups(CurrentObjectAppearance);
            var dialog = new SaveFileDialog { Filter = "PNG image|*.png", FileName = $"{CurrentObjectAppearance.Id}.png" };
            if (dialog.ShowDialog(Window.GetWindow((FrameworkElement)sender)) != true) return;
            int width = groups[0].Width, height = groups.Sum(g => g.Height);
            if ((long)width * height > 64000000) throw new InvalidDataException("Spritesheet exceeds 64 megapixels.");
            var pixels = new byte[width * height * 4];
            int top = 0;
            foreach (var group in groups)
            {
                for (int i = 0; i < group.Ids.Length; i++)
                {
                    var rect = group.Position(i);
                    var tile = TexturePixels(group.Ids[i], group);
                    for (int row = 0; row < rect.Height; row++)
                        Buffer.BlockCopy(tile, row * rect.Width * 4, pixels, ((top + rect.Y + row) * width + rect.X) * 4, rect.Width * 4);
                }
                top += group.Height;
            }
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
            using var output = File.Create(dialog.FileName);
            encoder.Save(output);
            StatusBar.ShowMessage($"Exported spritesheet · {width} × {height}");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export spritesheet"); }
    }

    private void ImportTextureSheet_Click(object sender, RoutedEventArgs e)
    {
        if (!isObjectLoaded || loadedAppearance == null || ObjListView.SelectedItems.Count != 1) return;
        if (!CommitBoundsTable() || hasPropertyChanges)
        {
            StatusBar.ShowMessage("Save the current object before importing a spritesheet.");
            return;
        }
        var dialog = new OpenFileDialog { Filter = "PNG image|*.png" };
        if (dialog.ShowDialog(Window.GetWindow((FrameworkElement)sender)) != true) return;
        try
        {
            using var input = File.OpenRead(dialog.FileName);
            var decoder = new PngBitmapDecoder(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            ImportTextureSheet(decoder.Frames[0]);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Import spritesheet"); }
    }

    private void ImportTextureSheet(BitmapSource source)
    {
        var original = loadedAppearance;
        var updated = original.FrameGroup.Count == 0 ? CurrentObjectAppearance.Clone() : original.Clone();
        var groups = TextureGroups(updated);
        var selected = groups.Length == 1 ? groups[0] : groups[CurrentGroupIndex];
        int fullHeight = groups.Sum(g => g.Height);
        if (source.PixelHeight == selected.Height) groups = [selected];
        if (source.PixelWidth != selected.Width || source.PixelHeight != groups.Sum(g => g.Height))
            throw new InvalidDataException($"Expected {selected.Width} × {selected.Height} for this group or {selected.Width} × {fullHeight} for the full sheet.");
        var image = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var images = new List<BitmapSource>();
        var changes = new List<(SpriteInfo Info, int Slot, int Image)>();
        int top = 0;
        foreach (var group in groups)
        {
            var info = updated.FrameGroup[groups.Length == 1 ? CurrentGroupIndex : Array.IndexOf(groups, group)].SpriteInfo;
            for (int i = 0; i < group.Ids.Length; i++)
            {
                var rect = group.Position(i);
                rect.Y += top;
                var tile = new byte[rect.Width * rect.Height * 4];
                image.CopyPixels(rect, tile, rect.Width * 4, 0);
                var old = TexturePixels(group.Ids[i], group);
                bool empty = true;
                for (int p = 0; p < tile.Length; p += 4)
                {
                    if (tile[p] == 255 && tile[p + 1] == 0 && tile[p + 2] == 255 && tile[p + 3] == 255)
                        tile[p + 3] = 0;
                    if (tile[p + 3] == 0) Array.Clear(tile, p, 4);
                    else empty = false;
                    if (old[p + 3] == 0) Array.Clear(old, p, 4);
                }
                if (group.Ids[i] != EmptyDraftSlot && old.AsSpan().SequenceEqual(tile)) continue;
                if (IsLegacy && empty) info.SpriteId[i] = 0;
                else
                {
                    changes.Add((info, i, images.Count));
                    images.Add(BitmapSource.Create(rect.Width, rect.Height, 96, 96, PixelFormats.Bgra32, null, tile, rect.Width * 4));
                }
            }
            top += group.Height;
        }
        if (changes.Count == 0 && updated.Equals(original))
        {
            StatusBar.ShowMessage("Spritesheet is unchanged.");
            return;
        }
        int first = MainWindow.AllSprList.Count, next = first;
        var ids = new uint[images.Count];
        var sheets = new List<Catalog>();
        var updates = new Dictionary<Catalog, Catalog>();
        var reused = new List<int>();
        var streams = new List<MemoryStream>();
        if (IsLegacy)
        {
            if (MainWindow.GetCurrentPreset()?.Extended == false && first + images.Count - 1 > ushort.MaxValue)
                throw new InvalidDataException("The SPR sprite limit would be exceeded.");
            foreach (var tile in images)
            {
                ids[streams.Count] = (uint)next++;
                streams.Add(EncodeFlattenedSprite(tile));
            }
        }
        else if (images.Count > 0)
            next = StageFlattenedSheets(images, ids, sheets, updates, reused, first);
        foreach (var change in changes) change.Info.SpriteId[change.Slot] = ids[change.Image];
        var objects = ObjectGroup.Group;
        int index = objects.IndexOf(original);
        if (index < 0 || first == 0 || (IsModern && MainWindow.catalog.Any(s => s.Type == "sprite" && s.LastSpriteid >= first)))
            throw new InvalidDataException("Invalid object or sprite catalog.");
        int selectedGroup = CurrentGroupIndex;
        using var edit = BeginProjectEdit("import spritesheet");
        InstallTextureSprites(sheets, updates, reused, streams, first, next);
        objects[index] = updated;
        LoadSelectedObjectAppearances(updated);
        if (selectedGroup != 0) ChangeGroupType(selectedGroup);
        StatusBar.ShowMessage("Imported spritesheet.");
    }
}
