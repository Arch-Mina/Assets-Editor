using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Google.Protobuf;
using Newtonsoft.Json.Linq;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public partial class DatEditor
{
    internal (string Review, Func<object> Apply) ChatEditObject(JObject args)
    {
        int category = ChatCategory(args);
        uint id = ChatId(args);
        var (original, validate) = ChatTarget(args, category, id);
        var (updated, changes) = BuildChatEdit(args, category, original);
        bool duplicate = (bool?)args["duplicate"] == true;
        if (duplicate)
        {
            updated.Id = checked(GroupAt(category).Group.Max(x => x.Id) + 1);
            Utils.OnAppearanceCloned(original, ref updated);
            changes.Insert(0, $"Duplicate as #{updated.Id}");
        }
        if (original.Equals(updated)) throw new ArgumentException("Nothing changed.");
        return ($"Edit {ChatCategories[category]} #{id}\n" + string.Join("\n", changes), () =>
        {
            validate();
            if (duplicate)
            {
                using var edit = BeginProjectEdit("Asset Chat · duplicate", allGroups: true);
                var (group, items) = GroupAt(category);
                group.Add(updated);
                items.Add(new ShowList { Id = updated.Id });
                if (category == ObjectMenu.SelectedIndex) UpdateShowList(category, loadedAppearance?.Id);
            }
            else if (!ApplyScriptChanges(new() { [original] = updated }, "Asset Chat · edit object"))
                throw new InvalidOperationException("Could not edit object.");
            return new { applied = true, id = updated.Id, revision = projectRevision };
        });
    }

    private (Appearance Updated, List<string> Changes) BuildChatEdit(JObject args, int category, Appearance original)
    {
        var updated = original.Clone();
        var changes = new List<string>();
        var parser = JsonParser.Default;
        if (args["flags"] is JObject flags)
        {
            updated.Flags ??= new();
            foreach (var field in flags.Properties())
            {
                var descriptor = AppearanceFlags.Descriptor.Fields.InFieldNumberOrder()
                    .SingleOrDefault(f => f.Name == field.Name || f.JsonName == field.Name)
                    ?? throw new ArgumentException($"Unknown flag {field.Name}.");
                var patch = new JObject { [descriptor.JsonName] = field.Value };
                var parsed = parser.Parse<AppearanceFlags>(patch.ToString());
                descriptor.Accessor.Clear(updated.Flags);
                updated.Flags.MergeFrom(parsed);
                changes.Add(patch.ToString(Newtonsoft.Json.Formatting.None));
            }
        }
        if (args["frameGroups"] is JArray groups)
        {
            if (groups.Count is < 1 or > 2 || (category != 0 && groups.Count != 1))
                throw new ArgumentException("Invalid number of frame groups.");
            updated.FrameGroup.Clear();
            foreach (var entry in groups)
            {
                var group = parser.Parse<FrameGroup>(entry.ToString());
                var info = group.SpriteInfo ?? throw new ArgumentException("Missing spriteInfo.");
                long count = 1;
                foreach (uint dimension in new[] { info.PatternWidth, info.PatternHeight, info.PatternDepth, info.Layers })
                {
                    if (dimension == 0 || dimension > 255) throw new ArgumentException("Invalid dimensions.");
                    count *= dimension;
                }
                var animation = info.Animation;
                int phases = animation?.SpritePhase.Count ?? 1;
                if (phases is < 1 or > 255 || count * phases != info.SpriteId.Count ||
                    (animation != null && (animation.DefaultStartPhase >= phases ||
                    animation.SpritePhase.Any(p => p.DurationMin > p.DurationMax))) ||
                    info.SpriteId.Any(sprite => sprite > int.MaxValue || !MainWindow.SprLists.ContainsKey((int)sprite) ||
                        GetSheetData(sprite) == null))
                    throw new ArgumentException("Check frame count, animation timing and sprite IDs.");
                if (info.SpriteId.Select(sprite => GetSheetData(sprite).SpriteType).Distinct().Count() != 1)
                    throw new ArgumentException("Use one sprite size per group.");
                updated.FrameGroup.Add(group);
            }
            if (updated.FrameGroup.Select(g => g.FixedFrameGroup).Distinct().Count() != groups.Count)
                throw new ArgumentException("Duplicate frame group.");
            changes.Add($"Replace frame groups · {groups.Count} groups · {updated.FrameGroup.Sum(g => g.SpriteInfo.SpriteId.Count)} slots");
            changes.Add(groups.ToString(Newtonsoft.Json.Formatting.None));
        }
        if (args["name"] is JValue name && name.Type == JTokenType.String)
        {
            updated.Name = (string)name;
            changes.Add($"Name → {updated.Name}");
        }
        if (args["description"] is JValue description && description.Type == JTokenType.String)
        {
            updated.Description = (string)description;
            changes.Add($"Description → {updated.Description}");
        }
        return (updated, changes);
    }

    internal (string Review, Func<object> Apply) ChatPaint(JObject args, Func<string, BitmapSource> attachment)
    {
        int category = ChatCategory(args);
        uint id = ChatId(args);
        var (original, validate) = ChatTarget(args, category, id);
        var updated = original.Clone();
        var edits = args["edits"] as JArray;
        if (edits == null || edits.Count is < 1 or > 512) throw new ArgumentException("Expected 1–512 sprite edits.");
        var images = new List<BitmapSource>();
        var destinations = new Dictionary<(int Group, int Slot), int>();
        var summary = new List<string>();
        foreach (var edit in edits)
        {
            int group = (int)edit["group"], slot = (int)edit["slot"];
            var info = updated.FrameGroup[group].SpriteInfo;
            uint sprite = info.SpriteId[slot];
            if (sprite == 0 || !destinations.TryAdd((group, slot), images.Count))
                throw new ArgumentException("Protected sprite 0 or duplicate slot.");
            var source = ReadSceneSprite(sprite) ?? throw new ArgumentException("Missing sprite.");
            int width = source.PixelWidth, height = source.PixelHeight;
            string file = (string)edit["attachment"];
            if (file != null)
            {
                source = attachment(file);
                if (source.PixelWidth != width || source.PixelHeight != height)
                    throw new ArgumentException($"Expected an image of {width}×{height} pixels.");
            }
            var image = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[checked(width * height * 4)];
            image.CopyPixels(pixels, width * 4, 0);
            var commands = edit["draw"] as JArray ?? new JArray();
            if ((file == null && commands.Count == 0) || commands.Count > 4096)
                throw new ArgumentException("Expected drawing operations or an image attachment.");
            foreach (var command in commands)
            {
                int x = (int)command["x"], y = (int)command["y"];
                int w = (int?)command["width"] ?? 1, h = (int?)command["height"] ?? 1;
                string color = (string)command["color"];
                if (x < 0 || y < 0 || w < 1 || h < 1 || w > width - x || h > height - y ||
                    color == null || color.Length != 9 || color[0] != '#')
                    throw new ArgumentException("Use in-bounds rectangles with #RRGGBBAA colors.");
                byte[] rgba = Convert.FromHexString(color[1..]);
                for (int row = y; row < y + h; row++)
                    for (int col = x; col < x + w; col++)
                    {
                        int offset = (row * width + col) * 4;
                        pixels[offset] = rgba[2];
                        pixels[offset + 1] = rgba[1];
                        pixels[offset + 2] = rgba[0];
                        pixels[offset + 3] = rgba[3];
                    }
            }
            images.Add(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4));
            summary.Add($"Group {group} · slot {slot} · sprite {sprite} · {commands.Count} operations" +
                (file == null ? "" : $" · image {file}"));
            summary.Add(commands.ToString(Newtonsoft.Json.Formatting.None));
        }
        return ($"Paint {ChatCategories[category]} #{id} · {images.Count} slots\n" + string.Join("\n", summary), () =>
        {
            validate();
            return CommitChatGraphics(category, original, updated, images, replacements =>
            {
                foreach (var (position, index) in destinations)
                    updated.FrameGroup[position.Group].SpriteInfo.SpriteId[position.Slot] = replacements[index];
            });
        });
    }
}
