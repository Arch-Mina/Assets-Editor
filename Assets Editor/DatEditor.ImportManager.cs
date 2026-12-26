using Assets_Editor.Editor.Import;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        internal PendingImportReplace PendingImportReplace;
        private ListViewItem _importDropHighlightItem;

        internal MemoryStream CopySpriteStream(MemoryStream stream)
        {
            if (stream == null || stream.Length == 0)
                throw new InvalidDataException("A referenced sprite is missing from the import source.");
            return new MemoryStream(stream.ToArray());
        }

        internal IReadOnlyList<uint> AddImportedSpriteStreams(IList<MemoryStream> streams)
        {
            if (streams == null || streams.Count == 0)
                return [];

            var copies = streams.Select(CopySpriteStream).ToList();
            if (IsModern)
                return ImportStudioSprites(copies);

            if (MainWindow.MainSprStorage == null || MainWindow.AllSprList.Count == 0)
                throw new InvalidOperationException("Legacy sprite storage is not loaded.");

            using var edit = JoinOrBeginProjectEdit("import sprites", objects: false);
            var ids = new List<uint>(copies.Count);
            foreach (MemoryStream stream in copies)
            {
                uint sprId = (uint)MainWindow.AllSprList.Count;
                SetSprite((int)sprId, stream);
                StoreLegacyImportedSprite(sprId, stream);
                MainWindow.AllSprList.Add(new ShowList { Id = sprId });
                ids.Add(sprId);
            }

            CollectionViewSource.GetDefaultView(SprListView.ItemsSource)?.Refresh();
            RefreshSpriteStudioViews();
            return ids;
        }

        private static void StoreLegacyImportedSprite(uint id, MemoryStream stream)
        {
            if (MainWindow.MainSprStorage == null)
                throw new InvalidOperationException("Legacy sprite storage is not loaded.");

            MainWindow.MainSprStorage.SprLists[(int)id] = stream;
            MainWindow.MainSprStorage.Sprites[id] = new Sprite
            {
                ID = id,
                Transparent = MainWindow.MainSprStorage.Transparency,
                MemoryStream = stream,
            };
        }

        internal void AddImportedAppearances(
            IList<Appearance> appearances,
            int menuIndex,
            Func<uint, MemoryStream> fetchSprite)
        {
            if (appearances == null || appearances.Count == 0 || !AppearanceLanes.IsValid(menuIndex))
                return;

            using var edit = JoinOrBeginProjectEdit("import objects", allGroups: true);
            var (group, items) = GroupAt(menuIndex);
            foreach (Appearance source in appearances)
            {
                if (source == null)
                    continue;

                Appearance clone = source.Clone();
                RebaseImportedSprites(clone, fetchSprite);
                clone.AppearanceType = AppearanceLanes.TypeForMenuIndex(menuIndex);
                uint emptyFallback = menuIndex == 1 ? 100u : 1u;
                uint keepAbove = menuIndex == 1 ? 100u : 0u;
                clone.Id = NextImportedAppearanceId(group, source.Id, emptyFallback, keepAbove);
                Utils.OnAppearanceCloned(source, ref clone);
                group.Add(clone);
                items.Add(new ShowList { Id = clone.Id });
            }

            FillObjectGaps(menuIndex);
            ObjectMenu.SelectedIndex = menuIndex;
            UpdateShowList(menuIndex);
            RefreshAssetThumbnails();
            RefreshSpriteStudioViews();
        }

        internal bool ReplaceAppearanceInPlace(
            int menuIndex,
            Appearance target,
            Appearance importSource,
            Func<uint, MemoryStream> fetchSprite)
        {
            if (!AppearanceLanes.IsValid(menuIndex) || target == null || importSource == null)
                return false;

            var (group, items) = GroupAt(menuIndex);
            int slot = group.IndexOf(target);
            if (slot < 0)
                slot = group.ToList().FindIndex(appearance => appearance.Id == target.Id);
            if (slot < 0)
                return false;

            Appearance replacement = importSource.Clone();
            RebaseImportedSprites(replacement, fetchSprite);
            replacement.Id = group[slot].Id;
            replacement.AppearanceType = AppearanceLanes.TypeForMenuIndex(menuIndex);
            if (menuIndex == 1)
            {
                if (replacement.Flags?.Market != null)
                {
                    if (replacement.Flags.Market.HasTradeAsObjectId)
                        replacement.Flags.Market.TradeAsObjectId = replacement.Id;
                    if (replacement.Flags.Market.HasShowAsObjectId)
                        replacement.Flags.Market.ShowAsObjectId = replacement.Id;
                }
                if (replacement.Flags?.Cyclopediaitem != null && replacement.Flags.Cyclopediaitem.HasCyclopediaType)
                    replacement.Flags.Cyclopediaitem.CyclopediaType = replacement.Id;
            }

            group[slot] = replacement;
            ShowList row = items.FirstOrDefault(item => item.Id == replacement.Id);
            if (row != null && ObjectMenu.SelectedIndex == menuIndex)
                AnimateSelectedListItem(row);
            return true;
        }

        internal void FinishImportReplace(int replaced)
        {
            if (replaced <= 0)
                return;
            RefreshAssetThumbnails();
            RefreshSpriteStudioViews();
            if (ObjListView.SelectedItem is ShowList)
                LoadObjectSelection();
        }

        internal void NavigateObjectListTo(int menuIndex, uint id)
        {
            if (!AppearanceLanes.IsValid(menuIndex))
                return;
            if (ObjectMenu.SelectedIndex != menuIndex)
                ObjectMenu.SelectedIndex = menuIndex;
            UpdateShowList(menuIndex, id);
        }

        private void RebaseImportedSprites(Appearance appearance, Func<uint, MemoryStream> fetchSprite)
        {
            var streams = new List<MemoryStream>();
            var slots = new List<(int Group, int Index)>();
            for (int groupIndex = 0; groupIndex < appearance.FrameGroup.Count; groupIndex++)
            {
                var spriteIds = appearance.FrameGroup[groupIndex].SpriteInfo?.SpriteId;
                if (spriteIds == null)
                    throw new InvalidDataException($"Appearance {appearance.Id} has incomplete frame groups.");
                for (int i = 0; i < spriteIds.Count; i++)
                {
                    if (IsLegacy && spriteIds[i] == 0)
                        continue;
                    MemoryStream fetched = fetchSprite(spriteIds[i]);
                    streams.Add(CopySpriteStream(fetched));
                    slots.Add((groupIndex, i));
                }
            }

            IReadOnlyList<uint> newIds = AddImportedSpriteStreams(streams);
            if (newIds.Count != slots.Count)
                throw new InvalidDataException("Incomplete imported sprite mapping.");
            for (int i = 0; i < slots.Count; i++)
                appearance.FrameGroup[slots[i].Group].SpriteInfo.SpriteId[slots[i].Index] = newIds[i];
        }

        internal System.Windows.Media.ImageSource CreateModernAppearancePreview(
            Appearance appearance,
            int menuIndex,
            Func<uint, MemoryStream> fetchSprite)
        {
            if (appearance?.FrameGroup == null || appearance.FrameGroup.Count == 0 || fetchSprite == null)
                return null;

            try
            {
                var group = appearance.FrameGroup[0];
                var info = group.SpriteInfo;
                if (info == null || info.SpriteId.Count == 0)
                    return null;

                int x = menuIndex is 0 or 2 ? Math.Clamp((int)info.PatternWidth - 1, 0, 2) : 0;
                int y = menuIndex == 2 ? Math.Clamp((int)info.PatternHeight - 1, 0, 1) : 0;
                int layers = menuIndex == 0 ? 1 : Math.Max(1, (int)info.Layers);
                int index = GetSpriteIndex(group, 0, x, y, 0, 0);
                if (index < 0 || index > info.SpriteId.Count - layers)
                    return null;

                var tiles = new System.Windows.Media.Imaging.BitmapSource[layers];
                for (int layer = 0; layer < layers; layer++)
                {
                    MemoryStream stream = fetchSprite(info.SpriteId[index + layer]);
                    tiles[layer] = Utils.CreateListThumbnail(stream);
                    if (tiles[layer] == null)
                        return null;
                }

                return layers == 1 ? tiles[0] : ComposeLayers(tiles);
            }
            catch
            {
                return null;
            }
        }

        internal void ClearImportDropHighlight()
        {
            if (_importDropHighlightItem != null)
            {
                _importDropHighlightItem.Opacity = 1;
                _importDropHighlightItem = null;
            }
        }

        internal void StageImportManagerReplace(DragEventArgs e, ImportObjectDragPayload payload, ShowList dropRow, int menuIdx)
        {
            if (payload?.SourceIndices == null || payload.SourceIndices.Count == 0)
                return;
            if (payload.CategoryIndex != menuIdx)
            {
                StatusBar.ShowMessage("You can only replace objects of the same type.");
                return;
            }

            int startIndex = ObjListView.Items.IndexOf(dropRow);
            if (startIndex < 0)
                return;

            int slotCount = Math.Min(payload.SourceIndices.Count, ObjListView.Items.Count - startIndex);
            if (slotCount <= 0)
                return;

            var targets = new List<Appearance>(slotCount);
            var (group, _) = GroupAt(menuIdx);
            for (int i = 0; i < slotCount; i++)
            {
                ShowList row = (ShowList)ObjListView.Items[startIndex + i];
                Appearance appearance = group.FirstOrDefault(item => item.Id == row.Id);
                if (appearance == null)
                    break;
                targets.Add(appearance);
            }
            if (targets.Count == 0)
                return;

            e.Effects = DragDropEffects.Link;
            var sourceIndices = payload.SourceIndices.Take(targets.Count).ToList();
            PendingImportReplace = new PendingImportReplace
            {
                SourceCategoryIndex = payload.CategoryIndex,
                SourceIndices = sourceIndices,
                TargetAppearances = targets,
            };
        }
    }
}
