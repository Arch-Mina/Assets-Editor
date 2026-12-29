using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json.Linq;
using Catalog = Assets_Editor.MainWindow.Catalog;

namespace Assets_Editor;

public partial class DatEditor
{
    private object ChatPalette(Tibia.Protobuf.Appearances.Appearance obj, int category, JObject args)
    {
        int layer = (int?)args["layer"] ?? 0;
        if (layer < 0) throw new ArgumentException("Invalid layer.");
        var ids = obj.FrameGroup.Select(g => g.SpriteInfo)
            .Where(info => info != null && info.Layers > layer)
            .SelectMany(info => info.SpriteId.Where((id, index) => index % info.Layers == layer))
            .Distinct().Take(513).ToArray();
        if (ids.Length == 0 || ids.Length > 512) throw new ArgumentException("Expected 1–512 sprites on this layer.");
        var counts = new Dictionary<int, int>();
        foreach (uint id in ids)
        {
            var source = ReadSceneSprite(id) ?? throw new ArgumentException($"Missing sprite {id}.");
            var image = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int stride = image.PixelWidth * 4;
            var pixels = new byte[checked(stride * image.PixelHeight)];
            image.CopyPixels(pixels, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] == 0) continue;
                int rgb = (pixels[i + 2] << 16) | (pixels[i + 1] << 8) | pixels[i];
                counts[rgb] = counts.GetValueOrDefault(rgb) + 1;
            }
        }
        return new
        {
            category = ChatCategories[category], layer, sprites = ids.Length, distinctColors = counts.Count,
            colors = counts.OrderByDescending(c => c.Value).Take(32).Select(c => new { color = $"#{c.Key:X6}", pixels = c.Value })
        };
    }

    internal (string Review, Func<object> Apply) ChatRecolor(JObject args)
    {
        int category = ChatCategory(args);
        uint id = ChatId(args);
        var (original, Validate) = ChatTarget(args, category, id);
        string color = (string)args["color"] ?? "";
        string source = (string)args["source"];
        static byte[] Parse(string value)
        {
            if (value.Length != 7 || value[0] != '#' || !value[1..].All(Uri.IsHexDigit))
                throw new ArgumentException("Expected #RRGGBB.");
            return Convert.FromHexString(value[1..]);
        }
        var target = Parse(color);
        var match = source == null ? null : Parse(source);
        int tolerance = (int?)args["tolerance"] ?? 0;
        int strength = (int?)args["strength"] ?? 100;
        int? layer = (int?)args["layer"];
        if (strength is < 1 or > 100 || tolerance is < 0 or > 255 || layer < 0)
            throw new ArgumentException("Invalid strength, tolerance or layer.");
        var updated = original.Clone();
        var slots = new List<(Tibia.Protobuf.Appearances.SpriteInfo Info, int Slot)>();
        foreach (var group in updated.FrameGroup)
        {
            var info = group.SpriteInfo;
            if (info == null || info.Layers == 0 || info.Layers > int.MaxValue || info.SpriteId.Count % info.Layers != 0)
                throw new ArgumentException("Incomplete frame group.");
            for (int i = 0; i < info.SpriteId.Count; i++)
            {
                int index = i % (int)info.Layers;
                if (layer.HasValue ? index != layer : category == 0 && index != 0) continue;
                if (info.SpriteId[i] != 0) slots.Add((info, i));
            }
        }
        var ids = slots.Select(s => s.Info.SpriteId[s.Slot]).Distinct().ToArray();
        if (ids.Length == 0 || ids.Length > 2048) throw new ArgumentException("Select a layer with 1–2048 editable sprites.");
        string layers = layer?.ToString() ?? (category == 0 ? "0 (preserve outfit masks)" : "all");
        string filter = match == null ? "Tint visible pixels, preserve shading" : $"Replace {source} (tolerance {tolerance})";
        return ($"Recolor {ChatCategories[category]} #{id} · {original.Name}\n{filter} → {color} at {strength}%\n" +
            $"{ids.Length} sprites · all frames · layers {layers}\nKeep shared originals and sprite 0 intact.", () =>
        {
            Validate();
            var images = new List<BitmapSource>();
            var indices = new Dictionary<uint, int>();
            foreach (uint sprite in ids)
            {
                if (GetSheetData(sprite) == null || !MainWindow.SprLists.ContainsKey((int)sprite))
                    throw new ArgumentException($"Missing sprite {sprite}.");
                var bitmap = ReadSceneSprite(sprite) ?? throw new ArgumentException($"Missing sprite {sprite}.");
                var image = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
                int stride = image.PixelWidth * 4;
                var pixels = new byte[checked(stride * image.PixelHeight)];
                image.CopyPixels(pixels, stride, 0);
                bool changed = false;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    if (pixels[i + 3] == 0) continue;
                    if (match != null && (Math.Abs(pixels[i] - match[2]) > tolerance ||
                        Math.Abs(pixels[i + 1] - match[1]) > tolerance || Math.Abs(pixels[i + 2] - match[0]) > tolerance)) continue;
                    int light = match == null ? (29 * pixels[i] + 150 * pixels[i + 1] + 77 * pixels[i + 2]) / 256 : 255;
                    for (int channel = 0; channel < 3; channel++)
                    {
                        int old = pixels[i + channel];
                        int value = (old * (100 - strength) + target[2 - channel] * light * strength / 255 + 50) / 100;
                        changed |= value != old;
                        pixels[i + channel] = (byte)value;
                    }
                }
                if (!changed) continue;
                indices.Add(sprite, images.Count);
                images.Add(BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride));
            }
            if (images.Count == 0) return new { applied = false, reason = "No matching pixels." };
            return CommitChatGraphics(category, original, updated, images, replacements =>
            {
                foreach (var (info, slot) in slots)
                    if (indices.TryGetValue(info.SpriteId[slot], out int index)) info.SpriteId[slot] = replacements[index];
            });
        });
    }

    private (Tibia.Protobuf.Appearances.Appearance Original, Action Validate) ChatTarget(JObject args, int category, uint id)
    {
        var original = ChatObject(category, id);
        var snapshot = original.Clone();
        int revision = projectRevision;
        void Validate()
        {
            ValidateChatRevision(args);
            if (revision != projectRevision || !ReferenceEquals(ChatObject(category, id), original) || !snapshot.Equals(original))
                throw new InvalidOperationException("Save open drafts and inspect the modern appearance again.");
        }
        Validate();
        return (original, Validate);
    }

    private void ValidateChatRevision(JObject args)
    {
        if (IsLegacy || hasPropertyChanges || compilingOnClose || projectEdit != null ||
            !MainContent.IsHitTestVisible || projectRevision != (int?)args["revision"] ||
            OwnedWindows.OfType<SprEditor>().Any(w => w.HasUnsavedSheet) ||
            OwnedWindows.OfType<SpriteStudioWindow>().Any(w => w.HasUnsavedWork))
            throw new InvalidOperationException("Save open drafts and inspect the modern appearance again.");
    }

    private object CommitChatGraphics(int category, Tibia.Protobuf.Appearances.Appearance original,
        Tibia.Protobuf.Appearances.Appearance updated, List<BitmapSource> images, Action<uint[]> assign)
    {
        var sheets = new List<Catalog>();
        var updates = new Dictionary<Catalog, Catalog>();
        var reused = new List<int>();
        var replacements = new uint[images.Count];
        int first = MainWindow.AllSprList.Count;
        if (first == 0 || MainWindow.catalog.Any(s => s.Type == "sprite" && s.LastSpriteid >= first))
            throw new InvalidOperationException("Inconsistent sprite catalog.");
        int next = StageFlattenedSheets(images, replacements, sheets, updates, reused, first);
        assign(replacements);
        using (BeginProjectEdit($"Asset Chat · edit graphics {ChatCategories[category]} {original.Id}", allGroups: true))
        {
            foreach (var (sheet, staged) in updates)
            {
                TrackSheet(sheet);
                sheet.File = staged.File;
                sheet.PendingSheetData = staged.PendingSheetData;
            }
            foreach (int slot in reused) SetSprite(slot, null);
            MainWindow.catalog.AddRange(sheets);
            for (int slot = first; slot < next; slot++)
            {
                SetSprite(slot, null);
                MainWindow.AllSprList.Add(new ShowList { Id = (uint)slot });
            }
            var group = GroupAt(category).Group;
            group[group.IndexOf(original)] = updated;
            CollectionViewSource.GetDefaultView(SprListView.ItemsSource)?.Refresh();
            if (ReferenceEquals(loadedAppearance, original)) LoadSelectedObjectAppearances(updated);
        }
        return new { applied = true, sprites = images.Count, revision = projectRevision };
    }
}
