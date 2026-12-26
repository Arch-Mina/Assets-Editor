using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using Tibia.Protobuf.Appearances;
using Catalog = Assets_Editor.MainWindow.Catalog;

namespace Assets_Editor;

public partial class DatEditor
{
    private void FlattenLayers_Click(object sender, RoutedEventArgs e)
    {
        if (!isObjectLoaded || IsOutfitsMenuOpened() || loadedAppearance == null)
            return;
        if (ObjListView.SelectedItems.Count != 1)
        {
            StatusBar.ShowMessage("Select one object to flatten its layers.");
            return;
        }
        if (!CommitBoundsTable() || hasPropertyChanges)
        {
            StatusBar.ShowMessage("Save the current object before flattening layers.");
            return;
        }

        var group = ObjectGroup.Group;
        int position = group.IndexOf(loadedAppearance);
        if (position < 0)
            return;
        var flattened = loadedAppearance.Clone();
        var sprites = new List<BitmapSource>();
        var sheets = new List<Catalog>();
        var updates = new Dictionary<Catalog, Catalog>();
        var reused = new List<int>();
        var streams = new List<MemoryStream>();
        int first = MainWindow.AllSprList.Count;
        int next = first;
        try
        {
            var combinations = new Dictionary<string, int>();
            var sources = new Dictionary<uint, BitmapSource>();
            BitmapSource ReadLayer(uint id)
            {
                if (!sources.TryGetValue(id, out var image))
                {
                    if (!MainWindow.SprLists.ContainsKey((int)id))
                        throw new InvalidDataException($"Missing sprite {id}.");
                    image = IsModern ? ReadSheetSprite(id) : Utils.ToPreviewSource(GetPreviewSpriteStream(id));
                    if (image == null)
                        throw new InvalidDataException($"Missing sheet for sprite {id}.");
                    if (IsModern)
                    {
                        var size = SpriteSizes[GetSheetData(id).SpriteType];
                        if (image.PixelWidth != size.Width || image.PixelHeight != size.Height)
                            throw new InvalidDataException($"Sprite {id} does not match the catalog size {size}.");
                    }
                    sources.Add(id, image);
                }
                return image;
            }

            var references = new List<(SpriteInfo Info, int Slot, int Sprite)>();
            foreach (var frame in flattened.FrameGroup)
            {
                var info = frame.SpriteInfo;
                int layers = (int)(IsLegacy ? info.PatternLayers : info.Layers);
                if (layers <= 1)
                    continue;
                int tiles = IsLegacy ? checked((int)(info.PatternWidth * info.PatternHeight)) : 1;
                int stride = checked(tiles * layers);
                if (stride <= 0 || info.SpriteId.Count == 0 || info.SpriteId.Count % stride != 0)
                    throw new InvalidDataException("Invalid layer layout.");

                var ids = info.SpriteId.ToArray();
                info.SpriteId.Clear();
                for (int start = 0; start < ids.Length; start += stride)
                {
                    for (int tile = 0; tile < tiles; tile++)
                    {
                        var stack = new uint[layers];
                        for (int layer = 0; layer < layers; layer++)
                            stack[layer] = ids[start + layer * tiles + tile];
                        if (IsLegacy && stack.All(id => id == 0))
                        {
                            info.SpriteId.Add(0);
                            continue;
                        }
                        string key = string.Join(",", stack);
                        if (!combinations.TryGetValue(key, out int index))
                        {
                            index = sprites.Count;
                            combinations.Add(key, index);
                            var images = stack.Select(ReadLayer).ToArray();
                            var combined = ComposeLayers(images);
                            if (images.Any(image => image.PixelWidth > combined.PixelWidth || image.PixelHeight > combined.PixelHeight))
                                throw new InvalidDataException("Flattening would crop the sprite.");
                            sprites.Add(combined);
                        }
                        references.Add((info, info.SpriteId.Count, index));
                        info.SpriteId.Add(0);
                    }
                }
                if (IsLegacy)
                    info.PatternLayers = 1;
                else
                    info.Layers = 1;
            }

            var newIds = new uint[sprites.Count];
            if (IsLegacy)
            {
                if (MainWindow.GetCurrentPreset()?.Extended == false && first + sprites.Count - 1 > ushort.MaxValue)
                    throw new InvalidDataException("The SPR sprite limit would be exceeded.");
                for (int i = 0; i < sprites.Count; i++)
                {
                    newIds[i] = (uint)next++;
                    streams.Add(EncodeFlattenedSprite(sprites[i]));
                }
            }
            else
                next = StageFlattenedSheets(sprites, newIds, sheets, updates, reused, first);
            foreach (var (info, slot, sprite) in references)
                info.SpriteId[slot] = newIds[sprite];
        }
        catch (Exception ex)
        {
            StatusBar.ShowMessage($"Unable to flatten layers. {ex.Message}");
            return;
        }

        using var edit = BeginProjectEdit("flatten layers");
        InstallTextureSprites(sheets, updates, reused, streams, first, next);
        var pending = transparentSheets.FirstOrDefault(entry =>
            entry.ObjectType == flattened.AppearanceType && entry.ObjectId == flattened.Id);
        if (pending != null)
            SetObjectTransparency(flattened, pending.BaseAlpha);
        group[position] = flattened;
        LoadSelectedObjectAppearances(flattened);
        var sizes = sprites.Select(image => $"{image.PixelWidth}×{image.PixelHeight}").Distinct();
        StatusBar.ShowMessage($"Flattened object {flattened.Id} into one layer. {string.Join(", ", sizes)}");
    }

    private void InstallTextureSprites(List<Catalog> sheets, Dictionary<Catalog, Catalog> updates,
        List<int> reused, List<MemoryStream> streams, int first, int next)
    {
        foreach (var (original, staged) in updates)
        {
            projectEdit!.TrackSheet(original);
            original.File = staged.File;
            original.PendingSheetData = staged.PendingSheetData;
        }
        foreach (int id in reused)
            SetSprite(id, null!);
        MainWindow.catalog.AddRange(sheets);
        for (int id = first; id < next; id++)
        {
            SetSprite(id, IsLegacy ? streams[id - first] : null!);
            MainWindow.AllSprList.Add(new ShowList { Id = (uint)id });
        }
        CollectionViewSource.GetDefaultView(SprListView.ItemsSource).Refresh();
    }

    private static MemoryStream EncodeFlattenedSprite(BitmapSource image)
    {
        var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(stream);
        stream.Position = 0;
        return stream;
    }

    private int StageFlattenedSheets(List<BitmapSource> sprites, uint[] ids, List<Catalog> sheets,
        Dictionary<Catalog, Catalog> updates, List<int> reused, int next)
    {
        var reserved = CreateReservedSpriteSheetFileNames();
        var used = AllObjects(MainWindow.appearances)
            .SelectMany(item => item.FrameGroup)
            .Where(frame => frame.SpriteInfo != null)
            .SelectMany(frame => frame.SpriteInfo.SpriteId).ToHashSet();
        foreach (var change in transparentSheets)
            used.UnionWith(change.SpriteIds);
        var openSheets = OwnedWindows.OfType<SprEditor>().Select(window => window.EditedSheet).ToHashSet();
        var groups = Enumerable.Range(0, sprites.Count).GroupBy(i =>
            new System.Drawing.Size(sprites[i].PixelWidth, sprites[i].PixelHeight));
        foreach (var group in groups)
        {
            int type = SpriteSizes.IndexOf(group.Key);
            if (type < 0)
                throw new InvalidDataException($"Unsupported sprite size {group.Key}.");
            var layout = GetSpriteLayout(type);
            int capacity = layout.Cols * layout.Rows;
            var remaining = new Queue<int>(group);
            var candidates = MainWindow.catalog
                .Where(sheet => sheet.Type == "sprite" && sheet.SpriteType == type && !openSheets.Contains(sheet))
                .OrderByDescending(sheet => sheet.FirstSpriteid);
            // Look at the most recent matching sheet and any other sheets staged in this session.
            foreach (var original in candidates.Where((sheet, index) => index == 0 || sheet.PendingSheetData != null))
            {
                int count = original.LastSpriteid - original.FirstSpriteid + 1;
                if (count <= 0 || count > capacity || original.FirstSpriteid < 0 || original.LastSpriteid >= next)
                    continue;
                var slots = Enumerable.Range(0, count).Where(slot =>
                {
                    int id = original.FirstSpriteid + slot;
                    return id != 0 && !used.Contains((uint)id) && MainWindow.SprLists.ContainsKey(id);
                }).ToArray();
                if (slots.Length == 0)
                    continue;
                using var sheet = original.LoadSpriteSheet();
                if (sheet.Width != SprSheetWidth || sheet.Height != SprSheetHeight)
                    continue;
                var pixels = ReadPixels(sheet);
                var available = slots.Where(slot => IsEmptySlot(pixels, layout, slot)).Take(remaining.Count).ToArray();
                if (available.Length == 0)
                    continue;
                var staged = new Catalog();
                WriteSlots(sheet, original.FirstSpriteid, available);
                StageSpriteSheet(staged, sheet, reserved);
                updates.Add(original, staged);
                reused.AddRange(available.Select(slot => original.FirstSpriteid + slot));
                if (remaining.Count == 0)
                    break;
            }
            while (remaining.Count > 0)
            {
                using var sheet = new Bitmap(SprSheetWidth, SprSheetHeight, PixelFormat.Format32bppArgb);
                WriteSlots(sheet, next, Enumerable.Range(0, Math.Min(capacity, remaining.Count)));
                var entry = new Catalog
                {
                    Type = "sprite", SpriteType = type, Area = 0,
                    FirstSpriteid = next, LastSpriteid = checked(next + capacity - 1)
                };
                StageSpriteSheet(entry, sheet, reserved);
                sheets.Add(entry);
                next += capacity;
            }

            void WriteSlots(Bitmap sheet, int firstId, IEnumerable<int> slots)
            {
                var data = sheet.LockBits(new Rectangle(0, 0, sheet.Width, sheet.Height),
                    ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                try
                {
                    var pixels = new byte[checked(group.Key.Width * group.Key.Height * 4)];
                    foreach (int slot in slots)
                    {
                        int index = remaining.Dequeue();
                        ids[index] = (uint)(firstId + slot);
                        var tile = new FormatConvertedBitmap(sprites[index], System.Windows.Media.PixelFormats.Bgra32, null, 0);
                        int stride = group.Key.Width * 4;
                        tile.CopyPixels(pixels, stride, 0);
                        int x = slot % layout.Cols * stride;
                        int y = slot / layout.Cols * group.Key.Height;
                        for (int row = 0; row < group.Key.Height; row++)
                            Marshal.Copy(pixels, row * stride, data.Scan0 + (y + row) * data.Stride + x, stride);
                    }
                }
                finally
                {
                    sheet.UnlockBits(data);
                }
            }
        }
        return next;
    }

    private static bool IsEmptySlot(byte[] pixels, SpriteLayout layout, int slot)
    {
        int x = slot % layout.Cols * layout.SpriteSizeX;
        int y = slot / layout.Cols * layout.SpriteSizeY;
        for (int row = y; row < y + layout.SpriteSizeY; row++)
        {
            int offset = (row * SprSheetWidth + x) * 4 + 3;
            for (int col = 0; col < layout.SpriteSizeX; col++)
                if (pixels[offset + col * 4] != 0)
                    return false;
        }
        return true;
    }
}
