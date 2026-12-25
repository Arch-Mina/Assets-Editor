using Assets_Editor.Collection;
using Google.Protobuf;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        private CollectionStore _collectionStore;
        internal PendingCollectionReplace PendingCollectionReplace;
        private ListViewItem _collectionDropHighlightItem;

        private CollectionStore EnsureCollectionStore()
        {
            if (_collectionStore != null)
                return _collectionStore;

            try
            {
                var store = CollectionStore.FromSettings();
                store.Load();
                _collectionStore = store;
                return _collectionStore;
            }
            catch (Exception ex)
            {
                StatusBar.ShowMessage($"Failed to load collection: {ex.Message}");
                return null;
            }
        }

        private void AssetsCollection_Click(object sender, RoutedEventArgs e)
        {
            var store = EnsureCollectionStore();
            if (store == null)
                return;

            var window = new AssetsCollectionWindow(this, store) { Owner = this };
            window.Show();
        }

        internal void AddSelectedToCollection()
        {
            if (!IsModern)
            {
                StatusBar.ShowMessage("Add to Collection needs a modern assets client.");
                return;
            }

            var selected = ObjListView.SelectedItems.Cast<ShowList>().ToList();
            if (selected.Count == 0)
                return;

            var store = EnsureCollectionStore();
            if (store == null)
                return;

            var dialog = new AddToCollectionDialog(selected.Count, store.GetAllTags())
            {
                Owner = this,
            };
            if (dialog.ShowDialog() != true)
                return;

            int menuIdx = ObjectMenu.SelectedIndex;
            int added = 0;
            int duplicates = 0;
            int failed = 0;

            foreach (var item in selected)
            {
                Appearances single;
                try
                {
                    single = SerializeCollectionSingle(menuIdx, item.Id);
                }
                catch
                {
                    failed++;
                    continue;
                }

                if (single == null)
                {
                    failed++;
                    continue;
                }

                try
                {
                    var result = store.Add(single, dialog.SelectedTags);
                    if (result.AlreadyExisted) duplicates++;
                    else added++;
                }
                catch
                {
                    failed++;
                }
            }

            StatusBar.ShowMessage(BuildCollectionAddSummary(added, duplicates, failed));
        }

        private static string BuildCollectionAddSummary(int added, int duplicates, int failed)
        {
            var parts = new List<string>(3);
            if (added > 0) parts.Add($"{added} added");
            if (duplicates > 0) parts.Add($"{duplicates} already in collection");
            if (failed > 0) parts.Add($"{failed} failed");
            return parts.Count == 0
                ? "Nothing to add."
                : "Collection: " + string.Join(", ", parts) + ".";
        }

        internal Appearances SerializeCollectionSingle(int objectMenuIndex, uint id)
        {
            var (group, _) = GroupAt(objectMenuIndex);
            var source = group.FirstOrDefault(item => item.Id == id);
            if (source == null)
                return null;

            Appearance clone = source.Clone();
            clone.SpriteData.Clear();
            uint counter = 0;
            foreach (var frame in clone.FrameGroup)
            {
                if (frame.SpriteInfo == null)
                    return null;

                var ids = frame.SpriteInfo.SpriteId;
                for (int i = 0; i < ids.Count; i++)
                {
                    var stream = MainWindow.getSpriteStream((int)ids[i]);
                    if (stream == null)
                        return null;
                    clone.SpriteData.Add(ByteString.CopyFrom(stream.ToArray()));
                    ids[i] = counter++;
                }
            }

            var package = new Appearances();
            switch (objectMenuIndex)
            {
                case 0: package.Outfit.Add(clone); break;
                case 1: package.Object.Add(clone); break;
                case 2: package.Effect.Add(clone); break;
                case 3: package.Missile.Add(clone); break;
                default: return null;
            }
            return package;
        }

        internal void ImportCollectionPackage(Appearances package)
        {
            if (!IsModern)
                throw new InvalidOperationException("Collection import needs a modern assets client.");
            if (package == null)
                throw new ArgumentNullException(nameof(package));

            using var edit = BeginProjectEdit("import collection objects", allGroups: true);
            importSprCounter = MainWindow.AllSprList.Count;
            importSprIdList.Clear();
            ImportAecAppearances(package);
            for (int category = 0; category < 4; category++)
                FillObjectGaps(category);
            RefreshAssetThumbnails();
            StatusBar.ShowMessage("Imported collection objects.");
        }

        internal void ApplyCollectionReplace(PendingCollectionReplace op, IReadOnlyList<Appearance> sources)
        {
            if (op?.SourceHashes == null || op.TargetAppearances == null || sources == null)
                return;
            if (!IsModern)
            {
                StatusBar.ShowMessage("Collection replace needs a modern assets client.");
                return;
            }

            int n = Math.Min(op.SourceHashes.Count, op.TargetAppearances.Count);
            n = Math.Min(n, sources.Count);
            if (n <= 0)
                return;

            using var edit = BeginProjectEdit("replace from collection", allGroups: true);
            importSprCounter = MainWindow.AllSprList.Count;
            importSprIdList.Clear();

            int replaced = 0;
            for (int i = 0; i < n; i++)
            {
                if (!ApplyCollectionReplaceOne(op.TargetMenuIndex, op.TargetAppearances[i], sources[i]))
                    break;
                replaced++;
            }

            if (replaced == 0)
                return;

            RefreshAssetThumbnails();
            if (ObjListView.SelectedItem is ShowList selected)
                LoadObjectSelection();

            StatusBar.ShowMessage(replaced == 1
                ? $"Replaced object #{op.TargetAppearances[0].Id} from collection."
                : $"Replaced {replaced} objects from collection.");
        }

        private bool ApplyCollectionReplaceOne(int targetMenuIndex, Appearance targetAppearance, Appearance source)
        {
            if (source == null || targetAppearance == null)
                return false;

            var (group, items) = GroupAt(targetMenuIndex);
            int targetIndex = group.IndexOf(targetAppearance);
            if (targetIndex < 0)
            {
                targetIndex = group.ToList().FindIndex(item => item.Id == targetAppearance.Id);
                if (targetIndex < 0)
                    return false;
            }

            uint targetId = group[targetIndex].Id;
            Appearance remapped = RemapCollectionAppearance(source);
            remapped.Id = targetId;
            if (targetMenuIndex == 1)
            {
                if (remapped.Flags?.Market != null && remapped.Flags.Market.HasTradeAsObjectId)
                    remapped.Flags.Market.TradeAsObjectId = targetId;
                if (remapped.Flags?.Market != null && remapped.Flags.Market.HasShowAsObjectId)
                    remapped.Flags.Market.ShowAsObjectId = targetId;
                if (remapped.Flags?.Cyclopediaitem != null && remapped.Flags.Cyclopediaitem.HasCyclopediaType)
                    remapped.Flags.Cyclopediaitem.CyclopediaType = targetId;
            }
            group[targetIndex] = remapped;

            ShowList row = items.FirstOrDefault(s => s.Id == targetId);
            if (row != null)
                AnimateSelectedListItem(row);

            return true;
        }

        private Appearance RemapCollectionAppearance(Appearance source)
        {
            Appearance clone = source.Clone();
            importSprIdList.Clear();
            var spriteStreams = new List<MemoryStream>();
            foreach (var spr in clone.SpriteData)
            {
                spriteStreams.Add(new MemoryStream(spr.ToByteArray()));
                importSprIdList[(uint)importSprIdList.Count] = 0;
            }

            var catalogList = CreateImportSpriteSheets(spriteStreams);
            int counter = 0;
            foreach (var frame in clone.FrameGroup)
            {
                if (frame.SpriteInfo == null)
                    continue;

                var ids = frame.SpriteInfo.SpriteId;
                for (int s = 0; s < ids.Count; s++)
                {
                    ids[s] = importSprIdList[(uint)counter];
                    counter++;
                }
            }

            foreach (var catalog in catalogList)
                MainWindow.catalog.Add(catalog);

            clone.SpriteData.Clear();
            return clone;
        }

        internal void ClearCollectionDropHighlight()
        {
            if (_collectionDropHighlightItem != null)
            {
                _collectionDropHighlightItem.Opacity = 1;
                _collectionDropHighlightItem = null;
            }
        }

        internal void StageCollectionReplace(DragEventArgs e, CollectionDragPayload payload, ShowList dropRow, int menuIdx)
        {
            if (!IsModern)
            {
                StatusBar.ShowMessage("Collection replace needs a modern assets client.");
                return;
            }
            if (payload?.SourceHashes == null || payload.SourceHashes.Count == 0)
                return;
            if (payload.SourceHashes.Any(string.IsNullOrWhiteSpace))
                return;

            if (payload.SourceMenuIndex != menuIdx)
            {
                StatusBar.ShowMessage("Can't replace: drop onto an object of the same kind.");
                return;
            }

            int startIndex = ObjListView.Items.IndexOf(dropRow);
            if (startIndex < 0)
                return;

            int slotCount = Math.Min(payload.SourceHashes.Count, ObjListView.Items.Count - startIndex);
            if (slotCount <= 0)
                return;

            var targets = new List<Appearance>(slotCount);
            var hashes = new List<string>(slotCount);
            var (group, _) = GroupAt(menuIdx);
            for (int i = 0; i < slotCount; i++)
            {
                ShowList row = (ShowList)ObjListView.Items[startIndex + i];
                Appearance app = group.FirstOrDefault(item => item.Id == row.Id);
                if (app == null)
                    break;
                targets.Add(app);
                hashes.Add(payload.SourceHashes[i]);
            }
            if (targets.Count == 0)
                return;

            e.Effects = DragDropEffects.Link;
            PendingCollectionReplace = new PendingCollectionReplace
            {
                SourceHashes = hashes,
                TargetAppearances = targets,
                TargetMenuIndex = menuIdx,
            };
        }
    }
}
