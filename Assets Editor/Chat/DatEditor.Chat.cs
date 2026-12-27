using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Newtonsoft.Json.Linq;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public partial class DatEditor
{
    private static readonly string[] ChatCategories = ["outfit", "item", "effect", "missile"];

    internal object ChatContext() => new
    {
        format = IsModern ? "modern" : "legacy",
        revision = projectRevision,
        pendingCompilation = projectRevision != compiledRevision || soundSummary?.Dirty == true,
        activeTab = (ViewTabControl.SelectedItem as System.Windows.Controls.TabItem)?.Name,
        counts = Enumerable.Range(0, 4).ToDictionary(i => ChatCategories[i], i => GroupAt(i).Group.Count),
        category = ChatCategories.ElementAtOrDefault(ObjectMenu.SelectedIndex),
        selected = ObjListView.SelectedItems.Cast<ShowList>().Take(100).Select(x => x.Id).ToArray(),
        sprites = SprListView.SelectedItems.Cast<ShowList>().Take(100).Select(x => x.Id).ToArray(),
        current = CurrentObjectAppearance?.Id,
        name = CurrentObjectAppearance == null ? null : A_FlagName.Text,
        unsavedDraft = hasPropertyChanges
    };

    internal object ChatRead(string tool, JObject args)
    {
        if (tool == "editor_context") return ChatContext();
        if (tool == "search_appearances") return SearchChatObjects(args);
        if (IsModern && tool == "special_meanings")
            return MainWindow.appearances.SpecialMeaningAppearanceIds is { } meanings
                ? JObject.Parse(JsonFormatter.Default.Format(meanings)) : new JObject();
        if (IsModern && tool == "search_bestiary")
        {
            var entry = MainWindow.catalog.SingleOrDefault(c => c.Type == "staticdata")
                ?? throw new ArgumentException("No static data.");
            var data = ReadBestiary(entry);
            string query = (string)args["query"] ?? "";
            return data.Monsters.Select(c => (creature: c, boss: false)).Concat(data.Bosses.Select(c => (creature: c, boss: true)))
                .Where(x => x.creature.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || x.creature.Id.ToString() == query)
                .Skip((int?)args["offset"] ?? 0).Take(50)
                .Select(x => new { x.boss, creature = JObject.Parse(JsonFormatter.Default.Format(x.creature)) }).ToArray();
        }
        uint id = ChatId(args);
        if (IsModern && tool == "item_sounds")
        {
            var folder = FindSoundFolder() ?? throw new ArgumentException("Locate sounds in Sound Editor first.");
            var bank = (soundSummary ??= new Audio.SoundCatalog(folder)).Bank;
            var groups = bank.Groups.Where(g => g.ItemIds.Contains(id)).ToArray();
            var loops = groups.SelectMany(g => g.Thresholds.Select(t => t.LoopId)).ToHashSet();
            return new
            {
                groups = groups.Select(g => new { g.Id, g.MaxDistance, thresholds = g.Thresholds.Select(t => new { t.Count, t.LoopId }) }),
                clips = bank.Clips.Where(c => loops.Contains(c.Id)).Select(c => new { c.Id, c.Filename })
            };
        }
        if (tool == "preview_sprite")
        {
            if (IsLegacy && id == 0) return new { empty = true };
            if (id > int.MaxValue || (IsLegacy && !MainWindow.sprites.ContainsKey(id)))
                throw new ArgumentException("Unknown sprite.");
            return ChatPng($"Sprite {id}", IsModern ? ReadSceneSprite(id) : Utils.ToPreviewSource(GetPreviewSpriteStream(id)));
        }
        if (tool == "inspect_proficiency" && IsModern)
            return LoadProficiencies().FirstOrDefault(p => (uint?)p["ProficiencyId"] == id)
                ?? throw new ArgumentException("Unknown proficiency.");

        int category = ChatCategory(args);
        var obj = ChatObject(category, id);
        if (tool == "inspect_palette" && IsModern)
            return ChatPalette(obj, category, args);
        if (tool == "inspect_appearance")
        {
            if ((bool?)args["draft"] == true)
            {
                if (ObjectMenu.SelectedIndex != category || CurrentObjectAppearance?.Id != id || ObjListView.SelectedItems.Count != 1)
                    throw new ArgumentException("Select one matching appearance.");
                obj = CurrentObjectAppearance.Clone();
                obj.Flags ??= new();
                SaveCommonFlags(obj);
                SaveWingsOffset(obj.Flags);
                if (IsModern) SaveModernFlags(obj.Flags);
                else SaveLegacyFlags(obj.Flags);
            }
            return new { revision = projectRevision, appearance = JObject.Parse(JsonFormatter.Default.Format(obj)) };
        }
        if (tool == "preview_appearance" && obj.FrameGroup.FirstOrDefault() is { SpriteInfo: { } info } group)
        {
            int frame = (int?)args["frame"] ?? 0;
            if (frame < 0 || frame >= ThumbnailFrameCount(info))
                throw new ArgumentException("Unknown frame.");
            var reader = IsModern ? CreateModernThumbnailReader(group, category, false) : CreateThumbnailReader(obj, group);
            return ChatPng($"{ChatCategories[category]} {id} · {obj.Name}", reader(frame));
        }
        throw new ArgumentException("This tool is unavailable for the selected data.");
    }

    private static uint ChatId(JObject args) => args["id"]?.Type == JTokenType.Integer
        ? (uint)args["id"] : throw new ArgumentException("Expected an object ID.");

    private static int ChatCategory(JObject args)
    {
        int index = Array.IndexOf(ChatCategories, (string)args["category"]);
        return index >= 0 ? index : throw new ArgumentException("Unknown category.");
    }

    private Appearance ChatObject(int category, uint id) =>
        GroupAt(category).Group.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Unknown appearance.");

    private static object ChatPng(string name, BitmapSource source)
    {
        if (source == null) throw new ArgumentException("Image unavailable.");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new { name, imagePng = Convert.ToBase64String(stream.ToArray()) };
    }

    private object SearchChatObjects(JObject args)
    {
        int category = args["category"] == null ? -1 : ChatCategory(args);
        string query = (string)args["query"] ?? "";
        uint? sprite = (uint?)args["sprite"], proficiency = (uint?)args["proficiency"];
        int offset = Math.Max(0, (int?)args["offset"] ?? 0);
        var rows = (from i in Enumerable.Range(0, 4)
                    where category < 0 || category == i
                    from obj in GroupAt(i).Group
                    where query.Length == 0 || obj.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || obj.Id.ToString() == query
                    where proficiency == null || obj.Flags?.Proficiency?.ProficiencyId == proficiency
                    where sprite == null || obj.FrameGroup.Any(g => g.SpriteInfo?.SpriteId.Contains(sprite.Value) == true)
                    select new { category = ChatCategories[i], id = obj.Id, name = obj.Name, proficiency = obj.Flags?.Proficiency?.ProficiencyId })
                    .Skip(offset).Take(51).ToArray();
        return new { revision = projectRevision, results = rows.Take(50), more = rows.Length > 50 };
    }

    // Only metadata can change. IDs, frame references and sprite pixels are never accepted from the model.
    internal (string Review, Func<object> Apply) ChatProposal(JObject args)
    {
        int category = ChatCategory(args);
        uint id = ChatId(args);
        var original = ChatObject(category, id);
        var snapshot = original.Clone();
        var updated = original.Clone();
        int revision = projectRevision;
        void Validate()
        {
            if (IsLegacy || projectEdit != null || compilingOnClose || !MainContent.IsHitTestVisible ||
                hasPropertyChanges || revision != projectRevision || revision != (int?)args["revision"] ||
                !ReferenceEquals(original, ChatObject(category, id)) || !snapshot.Equals(original))
                throw new InvalidOperationException("Save any draft and inspect the current modern object and revision again.");
        }
        Validate();
        var changes = new List<string>();
        foreach (var field in args.Properties())
        {
            switch (field.Name)
            {
                case "category": case "id": case "revision": break;
                case "name": case "description":
                    if (field.Value.Type != JTokenType.String || ((string)field.Value).Length > (field.Name == "name" ? 128 : 2048))
                        throw new ArgumentException("Invalid name or description.");
                    changes.Add($"{field.Name}   {JValue.CreateString(field.Name == "name" ? original.Name : original.Description).ToString(Newtonsoft.Json.Formatting.None)} → {field.Value.ToString(Newtonsoft.Json.Formatting.None)}");
                    if (field.Name == "name") updated.Name = (string)field.Value;
                    else updated.Description = (string)field.Value;
                    break;
                case "flags" when field.Value is JObject flags:
                    updated.Flags ??= new();
                    foreach (var flag in flags.Properties())
                    {
                        var descriptor = AppearanceFlags.Descriptor.FindFieldByName(flag.Name);
                        if (descriptor is not { FieldType: FieldType.Bool, IsRepeated: false, FieldNumber: <= 39 } ||
                            flag.Value.Type != JTokenType.Boolean)
                            throw new ArgumentException("Unsupported flag.");
                        bool enabled = (bool)flag.Value;
                        changes.Add($"{flag.Name}   {descriptor.Accessor.GetValue(updated.Flags)} → {enabled}");
                        if (enabled) descriptor.Accessor.SetValue(updated.Flags, true);
                        else descriptor.Accessor.Clear(updated.Flags);
                    }
                    break;
                default: throw new ArgumentException("Unsupported edit.");
            }
        }
        if (changes.Count == 0 || original.Equals(updated)) throw new ArgumentException("Nothing changed.");
        return ($"Change {ChatCategories[category]} #{id}?\n" + string.Join("\n", changes), () =>
        {
            Validate();
            if (!ApplyScriptChanges(new() { [original] = updated }, $"Asset Chat · {ChatCategories[category]} {id}"))
                throw new InvalidOperationException("The object could not be updated.");
            return new { applied = true, revision = projectRevision };
        });
    }
}
