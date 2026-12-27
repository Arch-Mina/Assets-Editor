using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor.Editor.Import
{
    public static class ClientDiffService
    {
        public static List<AppearanceDiff> Compare(
            Appearances main,
            Func<int, MemoryStream> mainFetch,
            ImportSession import,
            IProgress<int> progress)
        {
            var results = new List<AppearanceDiff>();
            if (main == null || import?.Appearances == null)
                return results;

            long total = AppearanceSpriteComparer.WorkUnits(main, import);
            for (int menu = 0; menu < AppearanceLanes.Count; menu++)
            {
                total += AppearanceLanes.Lane(import.Appearances, menu)?.Count ?? 0;
                total += AppearanceLanes.Lane(main, menu)?.Count ?? 0;
            }

            var compareProgress = new CompareProgress(total, progress);
            AppearanceSpriteComparer sprites = AppearanceSpriteComparer.Create(main, mainFetch, import, compareProgress);

            for (int menu = 0; menu < AppearanceLanes.Count; menu++)
            {
                var importLane = AppearanceLanes.Lane(import.Appearances, menu);
                var mainLane = AppearanceLanes.Lane(main, menu);
                if (importLane == null || mainLane == null)
                    continue;

                var mainById = new Dictionary<uint, Appearance>();
                foreach (var appearance in mainLane)
                {
                    if (IsRealAppearance(appearance))
                        mainById[appearance.Id] = appearance;
                }
                var importIds = new HashSet<uint>(importLane.Where(IsRealAppearance).Select(appearance => appearance.Id));

                foreach (var imported in importLane)
                {
                    if (!IsRealAppearance(imported))
                    {
                        compareProgress.Tick();
                        continue;
                    }

                    if (!mainById.TryGetValue(imported.Id, out var host))
                    {
                        results.Add(new AppearanceDiff
                        {
                            Id = imported.Id,
                            MenuIndex = menu,
                            Type = imported.AppearanceType,
                            Kind = DiffKind.New,
                            Import = imported,
                        });
                    }
                    else
                    {
                        string summary = DescribeDifference(imported, host, sprites);
                        results.Add(new AppearanceDiff
                        {
                            Id = imported.Id,
                            MenuIndex = menu,
                            Type = imported.AppearanceType,
                            Kind = summary.Length == 0 ? DiffKind.Identical : DiffKind.Changed,
                            Summary = summary,
                            Import = imported,
                            Main = host,
                        });
                    }
                    compareProgress.Tick();
                }

                foreach (var host in mainLane)
                {
                    if (!IsRealAppearance(host))
                    {
                        compareProgress.Tick();
                        continue;
                    }

                    if (!importIds.Contains(host.Id))
                    {
                        results.Add(new AppearanceDiff
                        {
                            Id = host.Id,
                            MenuIndex = menu,
                            Type = host.AppearanceType,
                            Kind = DiffKind.Removed,
                            Main = host,
                        });
                    }
                    compareProgress.Tick();
                }
            }

            return results;
        }

        private static string DescribeDifference(
            Appearance imported,
            Appearance host,
            AppearanceSpriteComparer sprites)
        {
            var parts = new List<string>();

            try
            {
                if (!sprites.SpritesEqual(imported, host))
                    parts.Add("sprites");
            }
            catch
            {
                parts.Add("sprites?");
            }

            if (!Equals(imported.Flags, host.Flags))
            {
                if (imported.Flags == null || host.Flags == null)
                {
                    parts.Add("flags");
                }
                else
                {
                    var changed = DiffFlagFields(imported.Flags, host.Flags).Select(HumanizeFlagName).ToList();
                    if (changed.Count == 0)
                        parts.Add("flags");
                    else if (changed.Count <= 6)
                        parts.Add("flags: " + string.Join("/", changed));
                    else
                        parts.Add($"flags: {string.Join("/", changed.Take(6))}/+{changed.Count - 6} more");
                }
            }

            if (!FrameGroupsMatch(imported, host))
                parts.Add("layout");

            if (!string.Equals(imported.Name ?? string.Empty, host.Name ?? string.Empty, StringComparison.Ordinal))
                parts.Add("name");

            return string.Join(", ", parts);
        }

        private static string HumanizeFlagName(string fieldName) => fieldName switch
        {
            "Unpass" => "impassable",
            "Unmove" => "unmoveable",
            "Unsight" => "blocks sight",
            "Avoid" => "avoid",
            "Take" => "pickupable",
            "Liquidcontainer" => "liquid container",
            "Liquidpool" => "liquid pool",
            "Hang" => "hangable",
            "Hook" => "hook",
            "Rotate" => "rotatable",
            "Light" => "light",
            "DontHide" => "don't hide",
            "Translucent" => "translucent",
            "Shift" => "shift",
            "Height" => "elevation",
            "LyingObject" => "lying",
            "AnimateAlways" => "always animate",
            "Fullbank" => "full bank",
            "IgnoreLook" => "ignore look",
            "Clothes" => "clothes slot",
            "DefaultAction" => "default action",
            "Market" => "market",
            "Wrap" => "wrap",
            "Unwrap" => "unwrap",
            "TopEffect" => "top effect",
            "Usable" => "usable",
            "Upgradeclassification" => "upgrade class",
            "Wearout" => "wear out",
            "Clockexpire" => "clock expire",
            "Expire" => "expire",
            "Expirestop" => "expire stop",
            "DecoItemKit" => "deco kit",
            "SkillwheelGem" => "skillwheel gem",
            "DualWielding" => "dual wield",
            "Imbueable" => "imbueable",
            "Cyclopediaitem" => "cyclopedia",
            _ => fieldName,
        };

        private static IEnumerable<string> DiffFlagFields(Google.Protobuf.IMessage a, Google.Protobuf.IMessage b)
        {
            foreach (var field in a.Descriptor.Fields.InFieldNumberOrder())
            {
                object va = field.Accessor.GetValue(a);
                object vb = field.Accessor.GetValue(b);
                if (!Equals(va, vb))
                    yield return field.Name;
            }
        }

        private static bool FrameGroupsMatch(Appearance left, Appearance right)
        {
            if (left.FrameGroup.Count != right.FrameGroup.Count)
                return false;
            for (int i = 0; i < left.FrameGroup.Count; i++)
            {
                var a = left.FrameGroup[i].SpriteInfo;
                var b = right.FrameGroup[i].SpriteInfo;
                if (a == null || b == null)
                    return a == b;
                if (a.SpriteId.Count != b.SpriteId.Count ||
                    a.PatternWidth != b.PatternWidth ||
                    a.PatternHeight != b.PatternHeight ||
                    a.PatternDepth != b.PatternDepth ||
                    a.Layers != b.Layers ||
                    a.PatternX != b.PatternX ||
                    a.PatternY != b.PatternY ||
                    a.PatternZ != b.PatternZ ||
                    a.PatternLayers != b.PatternLayers ||
                    a.BoundingSquare != b.BoundingSquare ||
                    (a.Animation?.SpritePhase.Count ?? 0) != (b.Animation?.SpritePhase.Count ?? 0))
                    return false;
                if (a.Animation != null && b.Animation != null && !a.Animation.Equals(b.Animation))
                    return false;
            }
            return true;
        }

        private static bool IsRealAppearance(Appearance appearance) =>
            appearance?.FrameGroup != null && appearance.FrameGroup.Count > 0;
    }
}
