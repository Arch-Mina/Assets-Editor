using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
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
                            sprites.Add(ComposeLayers(stack.Select(ReadLayer).ToArray()));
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
                next = StageFlattenedSheets(sprites, newIds, sheets, first);
            foreach (var (info, slot, sprite) in references)
                info.SpriteId[slot] = newIds[sprite];
        }
        catch (Exception ex)
        {
            StatusBar.ShowMessage($"Unable to flatten layers. {ex.Message}");
            return;
        }

        using var edit = BeginProjectEdit("flatten layers");
        MainWindow.catalog.AddRange(sheets);
        for (int id = first; id < next; id++)
        {
            SetSprite(id, IsLegacy ? streams[id - first] : null!);
            MainWindow.AllSprList.Add(new ShowList { Id = (uint)id });
        }
        CollectionViewSource.GetDefaultView(SprListView.ItemsSource).Refresh();
        var pending = transparentSheets.FirstOrDefault(entry =>
            entry.ObjectType == flattened.AppearanceType && entry.ObjectId == flattened.Id);
        if (pending != null)
            SetObjectTransparency(flattened, pending.BaseAlpha);
        group[position] = flattened;
        LoadSelectedObjectAppearances(flattened);
        StatusBar.ShowMessage($"Flattened object {flattened.Id} into one layer.");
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

    private static int StageFlattenedSheets(List<BitmapSource> sprites, uint[] ids, List<Catalog> sheets, int next)
    {
        var reserved = CreateReservedSpriteSheetFileNames();
        var groups = Enumerable.Range(0, sprites.Count).GroupBy(i =>
            new System.Drawing.Size(sprites[i].PixelWidth, sprites[i].PixelHeight));
        foreach (var group in groups)
        {
            int type = SpriteSizes.IndexOf(group.Key);
            if (type < 0)
                throw new InvalidDataException($"Unsupported sprite size {group.Key}.");
            var layout = GetSpriteLayout(type);
            int capacity = layout.Cols * layout.Rows;
            foreach (var batch in group.Chunk(capacity))
            {
                using var sheet = new Bitmap(SprSheetWidth, SprSheetHeight, PixelFormat.Format32bppArgb);
                using (var graphics = Graphics.FromImage(sheet))
                {
                    for (int slot = 0; slot < batch.Length; slot++)
                    {
                        int index = batch[slot];
                        ids[index] = (uint)(next + slot);
                        using var stream = EncodeFlattenedSprite(sprites[index]);
                        using var tile = new Bitmap(stream);
                        graphics.DrawImageUnscaled(tile, slot % layout.Cols * group.Key.Width,
                            slot / layout.Cols * group.Key.Height);
                    }
                }
                var entry = new Catalog
                {
                    Type = "sprite", SpriteType = type, Area = 0,
                    FirstSpriteid = next, LastSpriteid = checked(next + capacity - 1)
                };
                StageSpriteSheet(entry, sheet, reserved);
                sheets.Add(entry);
                next += capacity;
            }
        }
        return next;
    }
}
