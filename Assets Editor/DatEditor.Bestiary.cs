using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using Assets_Editor.StaticAssets;
using Google.Protobuf;
using FrameGroup = Tibia.Protobuf.Appearances.FrameGroup;
using AppearanceFlags = Tibia.Protobuf.Appearances.AppearanceFlags;
using Catalog = Assets_Editor.MainWindow.Catalog;

namespace Assets_Editor;

public partial class DatEditor
{
    private void Bestiary_Click(object sender, RoutedEventArgs e)
    {
        if (!IsModern)
            return;
        try
        {
            var entry = MainWindow.catalog.SingleOrDefault(c => c.Type == "staticdata");
            var data = entry == null ? new BestiaryData(new StaticData()) : ReadBestiary(entry);
            var dialog = new BestiaryWindow(this, data);
            if (dialog.ShowDialog() != true || !dialog.Modified)
                return;
            var bytes = data.Serialize();
            var after = StageCatalogAsset(entry ?? new Catalog { Type = "staticdata" }, bytes, "dat");
            if (entry?.File != after.File)
                SaveCatalogEntry(entry, after, "edit bestiary");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(this, ex.Message, "Bestiary Editor");
        }
    }

    private static BestiaryData ReadBestiary(Catalog entry) => new(StaticData.Parser.ParseFrom(
        entry.PendingSheetData ?? File.ReadAllBytes(Path.Combine(MainWindow._assetsPath, entry.File))));

    private static void RemapBestiary(List<Catalog> catalog, Dictionary<uint, uint> outfits,
        Dictionary<uint, uint> items, Tibia.Protobuf.Appearances.Appearances original)
    {
        int index = catalog.FindIndex(c => c.Type == "staticdata");
        if (index < 0)
            return;
        var entry = catalog[index];
        var bestiary = ReadBestiary(entry);
        bool changed = false;
        var oldOutfits = original.Outfit.Select(a => a.Id).ToHashSet();
        var oldItems = original.Object.Select(a => a.Id).ToHashSet();
        foreach (var creature in bestiary.Monsters.Concat(bestiary.Bosses))
        {
            var outfit = creature.Outfit;
            if (outfit == null || !outfit.HasLookType && !outfit.HasItemId)
                continue;
            uint id = outfit.HasItemId ? outfit.ItemId : outfit.LookType;
            var map = outfit.HasItemId ? items : outfits;
            if (!map.TryGetValue(id, out uint replacement))
            {
                if ((outfit.HasItemId ? oldItems : oldOutfits).Contains(id))
                    throw new InvalidDataException($"Cannot remove appearance {id} used by {creature.Name}.");
                continue;
            }
            if (replacement == id)
                continue;
            if (outfit.HasItemId)
                outfit.ItemId = replacement;
            else
                outfit.LookType = replacement;
            changed = true;
        }
        if (changed)
            catalog[index] = StageCatalogAsset(entry, bestiary.Serialize(), "dat");
    }

    internal void PreviewCreature(ShowList preview, ObjectThumbnails thumbnails, Outfit outfit)
    {
        thumbnails.Remove(preview);
        bool item = outfit.HasItemId;
        uint id = item ? outfit.ItemId : outfit.LookType;
        var appearance = GroupAt(item ? 1 : 0).Group.FirstOrDefault(a => a.Id == id);
        var group = appearance?.FrameGroup.FirstOrDefault();
        if (group?.SpriteInfo == null)
            return;
        if (item)
        {
            LoadAppearanceThumbnail(thumbnails, preview, group, 1);
            return;
        }
        var snapshot = outfit.Clone();
        var flags = appearance!.Flags;
        thumbnails.Load(preview, 1, _ => RenderCreature(group, snapshot, flags));
    }

    internal System.Windows.Media.Imaging.BitmapSource? RenderCreature(FrameGroup group, Outfit outfit, AppearanceFlags? flags)
    {
        var info = group.SpriteInfo;
        int direction = Math.Clamp((int)info.PatternWidth - 1, 0, 2);
        var colors = outfit.Colors ?? new OutfitColors();
        System.Windows.Media.Color Color(uint index)
        {
            var color = Utils.GetOutfitColor((int)index);
            return System.Windows.Media.Color.FromRgb(color.R, color.G, color.B);
        }

        System.Drawing.Bitmap? Tile(int layer, int addon)
        {
            int index = GetSpriteIndex(group, layer, direction, addon, 0, 0);
            if (index < 0 || index >= info.SpriteId.Count)
                return null;
            uint id = info.SpriteId[index];
            if (MainWindow.SprLists.TryGetValue((int)id, out var stream) && stream != null)
                return new System.Drawing.Bitmap(new MemoryStream(stream.ToArray()));
            var source = ReadSheetSprite(id);
            if (source == null)
                return null;
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
            using var png = new MemoryStream();
            encoder.Save(png);
            png.Position = 0;
            using var bitmap = new System.Drawing.Bitmap(png);
            return new System.Drawing.Bitmap(bitmap);
        }

        using var result = Tile(0, 0);
        if (result == null)
            return null;
        bool reverse = direction switch
        {
            0 => flags?.ReverseAddonsNorth == true,
            1 => flags?.ReverseAddonsEast == true,
            2 => flags?.ReverseAddonsSouth == true,
            _ => false
        };
        int lastAddon = Math.Min(3, (int)info.PatternHeight) - 1;
        for (int position = 0; position <= lastAddon; position++)
        {
            int addon = AddonAt(position, lastAddon, reverse);
            if (addon > 0 && (outfit.Addons & (1u << (addon - 1))) == 0)
                continue;
            using var overlay = addon == 0 ? null : Tile(0, addon);
            var image = overlay ?? result;
            if (info.Layers > 1)
            {
                using var mask = Tile(1, addon);
                if (mask != null && mask.Size == image.Size)
                    Utils.ColorizeOutfit(mask, image, Color(colors.Head), Color(colors.Body), Color(colors.Legs), Color(colors.Feet));
            }
            if (overlay != null)
            {
                using var graphics = System.Drawing.Graphics.FromImage(result);
                graphics.DrawImageUnscaled(overlay, 0, 0);
            }
        }
        return Utils.ToPreviewSource(result);
    }
}

internal sealed class BestiaryData
{
    private readonly StaticData data;
    private readonly Google.Protobuf.Collections.RepeatedField<ByteString> bossRecords;
    internal readonly List<Creature> Bosses;
    internal Google.Protobuf.Collections.RepeatedField<Creature> Monsters => data.Monsters;

    internal BestiaryData(StaticData data)
    {
        this.data = data;
        // Field 4 holds houses with a beds field in the new layout, bosses in the old one.
        // Check the collection structure instead of mutable fields on individual monsters.
        bool modern = data.Field6.Count > 0 || data.Field4.Any(HasBeds) ||
                      data.Field4.Count == 0 && !data.Field5.Any(IsQuest);
        bossRecords = modern ? data.Field5 : data.Field4;
        Bosses = bossRecords.Select(bytes => Creature.Parser.ParseFrom(bytes)).ToList();
    }

    private static bool HasBeds(ByteString record)
    {
        using var input = record.CreateCodedInput();
        uint tag;
        while ((tag = input.ReadTag()) != 0)
        {
            if (tag == 40)
                return true;
            input.SkipLastField();
        }
        return false;
    }

    private static bool IsQuest(ByteString record) => Creature.Parser.ParseFrom(record).Outfit == null;

    internal void Replace(Creature original, Creature updated, bool boss)
    {
        bool wasBoss = Bosses.Contains(original);
        if (wasBoss == boss)
        {
            if (boss)
                Bosses[Bosses.IndexOf(original)] = updated;
            else
                data.Monsters[data.Monsters.IndexOf(original)] = updated;
        }
        else if (boss)
        {
            data.Monsters.Remove(original);
            Bosses.Add(updated);
        }
        else
        {
            Bosses.Remove(original);
            data.Monsters.Add(updated);
        }
    }

    internal byte[] Serialize()
    {
        bossRecords.Clear();
        bossRecords.Add(Bosses.Select(boss => boss.ToByteString()));
        return data.ToByteArray();
    }
}
