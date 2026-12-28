using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Google.Protobuf;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Tibia.Protobuf.Appearances;
using Catalog = Assets_Editor.MainWindow.Catalog;

namespace Assets_Editor;

public partial class DatEditor
{
    internal sealed record OptimizationOptions(bool MergeSprites, bool RemoveProficiencies, bool RemoveBlank,
        bool RemoveDuplicates, bool IgnoreFlags, bool RebuildSheets = false);

    private sealed record OptimizationState(Appearances Objects, List<Catalog> Catalog,
        ConcurrentDictionary<int, MemoryStream> Sprites, List<CatalogTransparency> Transparency, uint? Selection,
        int MergedSprites = 0, int RemovedProficiencies = 0);

    private void OptimizeAssets_Click(object sender, RoutedEventArgs e)
    {
        new OptimizeAssetsWindow(this) { Owner = this }.ShowDialog();
    }

    internal async Task OptimizeAssetsAsync(OptimizationOptions options, IProgress<string> progress, CancellationToken token)
    {
        if (hasPropertyChanges)
            throw new InvalidOperationException("Save the current object before optimizing.");
        if ((options.MergeSprites || options.RebuildSheets) &&
            (OwnedWindows.OfType<SprEditor>().Any() || OwnedWindows.OfType<SpriteStudioWindow>().Any()))
            throw new InvalidOperationException("Close the sprite sheet editor and Sprite Studio before rebuilding the sheets.");

        int category = ObjectMenu.SelectedIndex;
        var before = new OptimizationState(MainWindow.appearances.Clone(), [.. MainWindow.catalog],
            MainWindow.SprLists, CopyTransparency(), (ObjListView.SelectedItem as ShowList)?.Id);
        var after = await Task.Run(() => OptimizeAssets(before, options, category, progress, token), token);
        token.ThrowIfCancellationRequested();
        int removed = ObjectCount(before.Objects) - ObjectCount(after.Objects);
        if (before.Objects.Equals(after.Objects) && before.Catalog.SequenceEqual(after.Catalog) &&
            ReferenceEquals(before.Sprites, after.Sprites))
        {
            StatusBar.ShowMessage("No changes needed.");
            return;
        }

        int previous = projectRevision;
        int next = ++nextRevision;
        void Restore(OptimizationState state, int revision)
        {
            RestoreOptimization(state, category);
            projectRevision = revision;
        }
        Restore(after, next);
        history.Add("optimize assets", () => Restore(before, previous), () => Restore(after, next));
        StatusBar.ShowMessage($"Optimization complete. Merged {after.MergedSprites} sprites, removed {removed} objects and {after.RemovedProficiencies} proficiencies.");
    }

    private static int ObjectCount(Appearances objects) =>
        objects.Object.Count + objects.Outfit.Count + objects.Effect.Count + objects.Missile.Count;

    private static IEnumerable<Appearance> AllObjects(Appearances objects) =>
        objects.Object.Concat(objects.Outfit).Concat(objects.Effect).Concat(objects.Missile);

    private OptimizationState OptimizeAssets(OptimizationState before, OptimizationOptions options, int category,
        IProgress<string> progress, CancellationToken token)
    {
        var objects = before.Objects.Clone();
        var catalog = new List<Catalog>(before.Catalog);
        var sprites = before.Sprites;
        var transparency = before.Transparency.Select(entry =>
            new CatalogTransparency(entry.Catalog, entry.SpriteIds, entry.AlphaValue, entry.ObjectType, entry.ObjectId)
            { BaseAlpha = entry.BaseAlpha }).ToList();
        uint? selection = before.Selection;
        int mergedSprites = 0;
        int removedProficiencies = 0;
        PackedSprites? packed = null;
        bool updateSprites = options.MergeSprites || options.RebuildSheets;
        if (updateSprites || options.RemoveDuplicates)
            packed = RebuildSprites(before, options, progress, token);
        if (updateSprites && packed != null)
        {
            mergedSprites = packed.Ids.Count - packed.Ids.Values.Distinct().Count();
            if (IsLegacy || options.RebuildSheets || mergedSprites != 0 || transparency.Count != 0)
            {
                sprites = packed.Sprites;
                catalog.RemoveAll(entry => entry.Type == "sprite");
                catalog.AddRange(packed.Sheets);
                transparency = [];
            }
        }

        if (options.RemoveBlank || options.RemoveDuplicates)
        {
            progress.Report("Checking objects…");
            var groups = new[] { objects.Outfit, objects.Object, objects.Effect, objects.Missile };
            Dictionary<uint, uint>? outfitIds = null;
            Dictionary<uint, uint>? itemIds = null;
            for (int i = 0; i < groups.Length; i++)
            {
                var ids = CompactObjects(groups[i], options, packed?.TextureIds ?? packed?.Ids, token);
                if (i == 0)
                    outfitIds = ids;
                if (i == 1)
                    itemIds = ids;
                if (i == category && selection.HasValue)
                    selection = ids.GetValueOrDefault(selection.Value);
                var type = AppearanceTypeFor(i);
                foreach (var entry in transparency.Where(entry => entry.ObjectType == type))
                    entry.ObjectId = ids.GetValueOrDefault(entry.ObjectId);
            }
            if (itemIds != null)
                RemapItemReferences(objects, itemIds, before.Objects.Object.Select(item => item.Id).ToHashSet());
            if (IsModern && outfitIds != null && itemIds != null)
                RemapBestiary(catalog, outfitIds, itemIds, before.Objects);
            transparency.RemoveAll(entry => entry.ObjectId == 0);
        }
        if (updateSprites && packed != null)
        {
            foreach (var item in AllObjects(objects))
            {
                token.ThrowIfCancellationRequested();
                foreach (var frame in item.FrameGroup)
                {
                    if (frame.SpriteInfo == null)
                        continue;
                    var ids = frame.SpriteInfo.SpriteId;
                    for (int i = 0; i < ids.Count; i++)
                    {
                        if (!packed.Ids.TryGetValue(ids[i], out uint id))
                            throw new InvalidDataException($"Object {item.Id} refers to missing sprite {ids[i]}.");
                        ids[i] = id;
                    }
                }
            }
        }
        if (options.RemoveProficiencies && IsModern)
        {
            progress.Report("Checking proficiencies…");
            removedProficiencies = RemoveUnusedProficiencies(catalog, objects);
        }
        return new OptimizationState(objects, catalog, sprites, transparency, selection, mergedSprites, removedProficiencies);
    }

    private static bool IsBlank(Appearance item)
    {
        bool foundZero = false;
        foreach (var group in item.FrameGroup)
        {
            if (group.SpriteInfo == null)
                continue;
            foreach (var id in group.SpriteInfo.SpriteId)
            {
                if (id != 0 || foundZero)
                    return false;
                foundZero = true;
            }
        }
        if (item.Flags == null)
            return true;
        foreach (var field in AppearanceFlags.Descriptor.Fields.InFieldNumberOrder())
        {
            if (field.IsRepeated)
            {
                if (((System.Collections.IList)field.Accessor.GetValue(item.Flags)).Count > 0)
                    return false;
            }
            else if (field.Accessor.HasValue(item.Flags) && field.Accessor.GetValue(item.Flags) is not false)
                return false;
        }
        return true;
    }

    private sealed class ObjectTextureComparer(bool ignoreFlags, Dictionary<uint, uint>? spriteIds) : IEqualityComparer<Appearance>
    {
        private uint Texture(uint id) => spriteIds?.GetValueOrDefault(id, id) ?? id;

        public bool Equals(Appearance? left, Appearance? right)
        {
            if (left == null || right == null || left.FrameGroup.Count != right.FrameGroup.Count)
                return false;
            if (!ignoreFlags && !object.Equals(left.Flags, right.Flags))
                return false;
            for (int i = 0; i < left.FrameGroup.Count; i++)
            {
                var a = left.FrameGroup[i].SpriteInfo;
                var b = right.FrameGroup[i].SpriteInfo;
                if (a == null || b == null)
                {
                    if (a != b)
                        return false;
                    continue;
                }
                if (a.PatternWidth != b.PatternWidth || a.PatternHeight != b.PatternHeight ||
                    a.PatternDepth != b.PatternDepth || a.Layers != b.Layers || a.PatternX != b.PatternX ||
                    a.PatternY != b.PatternY || a.PatternZ != b.PatternZ || a.PatternLayers != b.PatternLayers ||
                    a.PatternFrames != b.PatternFrames || a.SpriteId.Count != b.SpriteId.Count)
                    return false;
                for (int index = 0; index < a.SpriteId.Count; index++)
                    if (Texture(a.SpriteId[index]) != Texture(b.SpriteId[index]))
                        return false;
            }
            return true;
        }

        public int GetHashCode(Appearance item)
        {
            var hash = new HashCode();
            if (!ignoreFlags)
                hash.Add(item.Flags);
            foreach (var frame in item.FrameGroup)
                if (frame.SpriteInfo != null)
                    foreach (var id in frame.SpriteInfo.SpriteId)
                        hash.Add(Texture(id));
            return hash.ToHashCode();
        }
    }

    private static Dictionary<uint, uint> CompactObjects(Google.Protobuf.Collections.RepeatedField<Appearance> group,
        OptimizationOptions options, Dictionary<uint, uint>? spriteIds, CancellationToken token)
    {
        var ids = new Dictionary<uint, uint>();
        if (group.Count == 0)
            return ids;
        var seen = new Dictionary<Appearance, uint>(new ObjectTextureComparer(options.IgnoreFlags, spriteIds));
        var ordered = group.OrderBy(item => item.Id).ToArray();
        uint next = ordered[0].Id;
        group.Clear();
        foreach (var item in ordered)
        {
            token.ThrowIfCancellationRequested();
            if (options.RemoveBlank && IsBlank(item))
                continue;
            if (options.RemoveDuplicates && seen.TryGetValue(item, out var existing))
            {
                ids.Add(item.Id, existing);
                continue;
            }
            ids.Add(item.Id, next);
            item.Id = next++;
            group.Add(item);
            if (options.RemoveDuplicates)
                seen.Add(item, item.Id);
        }
        return ids;
    }

    private static void RemapItemReferences(Appearances objects, Dictionary<uint, uint> ids, HashSet<uint> previousIds)
    {
        void Remap(IMessage? message)
        {
            if (message == null)
                return;
            foreach (var field in message.Descriptor.Fields.InFieldNumberOrder())
            {
                if (field.FieldType != Google.Protobuf.Reflection.FieldType.UInt32 ||
                    !field.Accessor.HasValue(message))
                    continue;
                var value = (uint)field.Accessor.GetValue(message);
                if (ids.TryGetValue(value, out var replacement))
                    field.Accessor.SetValue(message, replacement);
                else if (previousIds.Contains(value))
                    field.Accessor.Clear(message);
            }
        }

        Remap(objects.SpecialMeaningAppearanceIds);
        foreach (var item in AllObjects(objects))
        {
            var flags = item.Flags;
            if (flags == null)
                continue;
            if (flags.Market is { } market)
            {
                if (ids.TryGetValue(market.TradeAsObjectId, out var trade))
                    market.TradeAsObjectId = trade;
                else if (previousIds.Contains(market.TradeAsObjectId))
                    market.ClearTradeAsObjectId();
                if (ids.TryGetValue(market.ShowAsObjectId, out var show))
                    market.ShowAsObjectId = show;
                else if (previousIds.Contains(market.ShowAsObjectId))
                    market.ClearShowAsObjectId();
            }
            Remap(flags.Changedtoexpire);
            Remap(flags.Cyclopediaitem);
            foreach (var row in flags.Npcsaledata)
                if (ids.TryGetValue(row.CurrencyObjectTypeId, out var currency))
                    row.CurrencyObjectTypeId = currency;
                else if (previousIds.Contains(row.CurrencyObjectTypeId))
                    row.ClearCurrencyObjectTypeId();
        }
    }

    private static int RemoveUnusedProficiencies(List<Catalog> catalog, Appearances objects)
    {
        int removed = 0;
        var used = AllObjects(objects).Select(item => item.Flags?.Proficiency)
            .Where(flag => flag?.HasProficiencyId == true).Select(flag => flag.ProficiencyId).ToHashSet();
        for (int i = 0; i < catalog.Count; i++)
        {
            var entry = catalog[i];
            if (entry.Type != "proficiencies")
                continue;
            var records = ReadProficiencies(entry);
            var unused = records.Where(record => record["ProficiencyId"]?.Type == JTokenType.Integer &&
                !used.Contains(record["ProficiencyId"]!.Value<uint>())).ToArray();
            if (unused.Length == 0)
                continue;
            foreach (var record in unused)
                record.Remove();
            removed += unused.Length;
            catalog[i] = StageProficiencies(entry, records);
        }
        return removed;
    }

    private static JArray ReadProficiencies(Catalog entry)
    {
        var input = entry.PendingSheetData ?? File.ReadAllBytes(Path.Combine(MainWindow._assetsPath, entry.File));
        return JArray.Parse(Encoding.UTF8.GetString(input).TrimStart((char)0xfeff));
    }

    private static Catalog StageProficiencies(Catalog entry, JArray records)
    {
        var bytes = Encoding.UTF8.GetBytes(records.ToString(Formatting.Indented));
        return StageCatalogAsset(entry, bytes, "json");
    }

    private static Catalog StageCatalogAsset(Catalog entry, byte[] bytes, string extension)
    {
        string name = $"{entry.Type}-{Convert.ToHexStringLower(SHA256.HashData(bytes))}.{extension}";
        var path = Path.Combine(MainWindow._assetsPath, name);
        bool exists = File.Exists(path);
        if (exists && !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            throw new IOException($"Conflicting asset file {name}.");
        return new Catalog { Type = entry.Type, File = name, PendingSheetData = exists ? null : bytes,
            Area = entry.Area, Version = entry.Version };
    }

    private void RestoreOptimization(OptimizationState state, int category)
    {
        thumbnails.Clear();
        spriteThumbnails.Clear();
        lock (previewSheets)
        {
            previewSheets.Clear();
            previewOrder.Clear();
        }
        MainWindow.appearances = state.Objects.Clone();
        MainWindow.catalog = [.. state.Catalog];
        MainWindow.SprLists = state.Sprites;
        if (IsLegacy)
            MainWindow.MainSprStorage.SprLists = state.Sprites;
        transparentSheets = state.Transparency.Select(entry =>
            new CatalogTransparency(entry.Catalog, entry.SpriteIds, entry.AlphaValue, entry.ObjectType, entry.ObjectId)
            { BaseAlpha = entry.BaseAlpha }).ToList();
        deletingObjects = true;
        try
        {
            for (int i = 0; i < 4; i++)
            {
                var (group, items) = GroupAt(i);
                items.Clear();
                foreach (var item in group)
                    items.Add(new ShowList { Id = item.Id });
            }
            MainWindow.AllSprList = Enumerable.Range(0, state.Sprites.Count).Select(id => new ShowList { Id = (uint)id }).ToList();
            SprListView.ItemsSource = MainWindow.AllSprList;
            ObjectMenu.SelectedIndex = category;
            UpdateShowList(category, state.Selection);
        }
        finally
        {
            deletingObjects = false;
        }
        LoadObjectSelection();
        RefreshAssetThumbnails();
        foreach (var window in OwnedWindows.OfType<SprEditor>())
            window.RefreshSheetList();
    }
}
