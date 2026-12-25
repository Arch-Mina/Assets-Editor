using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tibia.Protobuf.Appearances;
using System.Windows.Data;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        internal readonly ObservableCollection<ShowList> ThingsOutfit = [];
        internal readonly ObservableCollection<ShowList> ThingsItem = [];
        internal readonly ObservableCollection<ShowList> ThingsEffect = [];
        internal readonly ObservableCollection<ShowList> ThingsMissile = [];

        private (Google.Protobuf.Collections.RepeatedField<Appearance> Group, ObservableCollection<ShowList> Items) ObjectGroup => GroupAt(ObjectMenu.SelectedIndex);

        private (Google.Protobuf.Collections.RepeatedField<Appearance> Group, ObservableCollection<ShowList> Items) GroupAt(int category) =>
            category switch
            {
                0 => (MainWindow.appearances.Outfit, ThingsOutfit),
                1 => (MainWindow.appearances.Object, ThingsItem),
                2 => (MainWindow.appearances.Effect, ThingsEffect),
                3 => (MainWindow.appearances.Missile, ThingsMissile),
                _ => throw new InvalidOperationException()
            };

        private Appearance FindAppearance(uint id) => ObjectGroup.Group.FirstOrDefault(item => item.Id == id);

        internal void ReplaceImportedAppearance(Appearance replacement)
        {
            var (group, _) = ObjectGroup;
            replacement.Id = ReplaceObjectAppearance.Id;
            group[group.IndexOf(ReplaceObjectAppearance)] = replacement;

            ReplaceObjectAppearance = null;
            LoadSelectedObjectAppearances(replacement);
            AnimateSelectedListItem((ShowList)ObjListView.SelectedItem);
        }

        internal void UpdateShowList(int selection, uint? preserveId = null) {
            if (ObjListView == null || selection < 0)
                return;

            ObservableCollection<ShowList> source =
                selection switch {
                    0 => ThingsOutfit,
                    1 => ThingsItem,
                    2 => ThingsEffect,
                    3 => ThingsMissile,
                    _ => ThingsOutfit
                };

            var view = (ListCollectionView)CollectionViewSource.GetDefaultView(source);
            if (view.CustomSort == null)
                view.CustomSort = Comparer<ShowList>.Create((left, right) => left.Id.CompareTo(right.Id));
            else
                view.Refresh();

            ObjListViewSelectedIndex.Minimum = IsLegacy ? (selection == 1 ? 100 : 1) : 0;
            thumbnails.Clear();
            ObjListView.ItemsSource = view;
            thumbnails.Refresh(ObjListView, AnimateSelectedListItem);

            // Restore item selection if ID is provided
            if (preserveId.HasValue) {
                foreach (ShowList item in view) {
                    if (item.Id == preserveId.Value) {
                        ObjListView.SelectedItem = item;
                        ObjListView.ScrollIntoView(item);
                        return;
                    }
                }
            }

            ObjListView.SelectedIndex = ObjListView.Items.Count > 0 ? 0 : -1;
        }

        private void ObjectMenuChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.OriginalSource == ObjectMenu)
                UpdateShowList(ObjectMenu.SelectedIndex);
        }

        private void ObjListView_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            thumbnails.Refresh(ObjListView, AnimateSelectedListItem);
        }

        private void ObjListViewSelectedIndex_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (ObjListView.IsLoaded)
            {
                foreach (ShowList item in ObjListView.Items)
                {
                    if (item.Id == ObjListViewSelectedIndex.Value)
                    {
                        ObjListView.SelectedItem = item;
                        ObjListView.ScrollIntoView(item);
                        break;
                    }
                }
            }

        }

        private bool deletingObjects;
        private Appearance? loadedAppearance;

        private void ObjListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (deletingObjects)
                return;
            if (loadedAppearance != null && ObjListView.SelectedItem is ShowList selected &&
                selected.Id == loadedAppearance.Id && ReferenceEquals(loadedAppearance, FindAppearance(selected.Id)))
                return;

            if (ObjListView.SelectedItems.Count == 0 && e.RemovedItems.Count > 0 &&
                ObjListView.Items.Contains(e.RemovedItems[0]))
            {
                ObjListView.SelectedItem = e.RemovedItems[0];
                return;
            }

            LoadObjectSelection();
        }

        private void LoadObjectSelection()
        {
            var item = ObjListView.SelectedItem as ShowList;
            var appearance = item == null ? null : FindAppearance(item.Id);
            if (appearance == null || appearance.FrameGroup.Count == 0)
            {
                StopAnimationPreview();
                CurrentObjectAppearance = null;
                loadedAppearance = null;
                isObjectLoaded = false;
                ResetDraftHistory();
                SpriteViewerGrid.Children.Clear();
                return;
            }

            var outfit = IsOutfitsMenuOpened();
            SprUpArrow.Visibility = SprDownArrow.Visibility = SprLeftArrow.Visibility = SprRightArrow.Visibility =
                outfit ? Visibility.Visible : Visibility.Hidden;
            OutfitOptions.Visibility = outfit ? Visibility.Visible : Visibility.Collapsed;
            bool showGroups = !IsLegacy || outfit && MainWindow.GetCurrentPreset()?.FrameGroups == true;
            GroupSelector.Visibility = GroupCountRow.Visibility = showGroups ? Visibility.Visible : Visibility.Collapsed;
            AddonSelector.Visibility = outfit ? Visibility.Visible : Visibility.Collapsed;
            if (IsLegacy)
                ObjListViewSelectedIndex.Value = (int)item.Id;
            LoadSelectedObjectAppearances(appearance);
        }

        private void LoadSelectedObjectAppearances(Appearance appearance)
        {
            StopAnimationPreview();
            isObjectLoaded = false;
            loadedAppearance = appearance;
            currentDraft = null;
            CurrentObjectAppearance = appearance.Clone();
            LoadCurrentObjectAppearances();
            hasPropertyChanges = false;
            isUpdatingFrame = true;
            try
            {
                SprGroupSlider.Value = 0;
            }
            finally
            {
                isUpdatingFrame = false;
            }
            ChangeGroupType(0);
            ResetDraftHistory();
        }

        private Appearance CreateObject(uint id)
        {
            var type = ObjectMenu.SelectedIndex switch
            {
                0 => APPEARANCE_TYPE.AppearanceOutfit,
                1 => APPEARANCE_TYPE.AppearanceObject,
                2 => APPEARANCE_TYPE.AppearanceEffect,
                3 => APPEARANCE_TYPE.AppearanceMissile,
                _ => throw new InvalidOperationException()
            };
            var info = new SpriteInfo { PatternWidth = 1, PatternHeight = 1 };
            if (IsLegacy)
            {
                info.PatternSize = 32;
                info.PatternLayers = info.PatternX = info.PatternY = info.PatternZ = info.PatternFrames = 1;
            }
            else
            {
                info.Layers = info.PatternDepth = 1;
            }
            info.SpriteId.Add(0);
            var appearance = new Appearance { Id = id, AppearanceType = type, Flags = new() };
            appearance.FrameGroup.Add(new FrameGroup
            {
                SpriteInfo = info,
                FixedFrameGroup = IsOutfitsMenuOpened() ? FIXED_FRAME_GROUP.OutfitIdle : FIXED_FRAME_GROUP.ObjectInitial
            });
            return appearance;
        }

        private void NewObject_Click(object sender, RoutedEventArgs e)
        {
            using var edit = BeginProjectEdit("create object");
            var (group, items) = ObjectGroup;
            uint firstId = ObjectMenu.SelectedIndex == 1 ? 100u : 1u;
            uint id = group.Count > 0 ? group.Max(item => item.Id) + 1 : firstId;
            group.Add(CreateObject(id));

            var item = new ShowList { Id = id };
            items.Add(item);
            ObjListView.SelectedItem = item;
            ObjListView.ScrollIntoView(item);
            StatusBar.ShowMessage("Object successfully created.");
        }

        private void ObjectClone_Click(object sender, RoutedEventArgs e)
        {
            using var edit = BeginProjectEdit("duplicate objects");
            List<ShowList> selectedItems = [.. ObjListView.SelectedItems.Cast<ShowList>()];
            if (selectedItems.Count == 0)
                return;

            var (group, targetList) = ObjectGroup;
            uint newId = group.Max(a => a.Id) + 1;
            foreach (var item in selectedItems)
            {
                var origItem = group.First(o => o.Id == item.Id);
                var clonedItem = origItem.Clone();
                clonedItem.Id = newId++;

                // update market/cyclopedia item ids if item was referencing to self
                Utils.OnAppearanceCloned(origItem, ref clonedItem);

                group.Add(clonedItem);

                targetList.Add(new ShowList { Id = clonedItem.Id });
            }
            ObjListView.SelectedItem = targetList[^1];
            ObjListView.ScrollIntoView(targetList[^1]);
            StatusBar.ShowMessage($"Successfully duplicated {selectedItems.Count} {(selectedItems.Count == 1 ? "object" : "objects")}.");
        }

        private void DeleteObject_Click(object sender, RoutedEventArgs e)
        {
            using var edit = BeginProjectEdit("delete objects");
            var (group, items) = ObjectGroup;
            var selected = ObjListView.SelectedItems.Cast<ShowList>().Select(item => item.Id).ToHashSet();
            if (selected.Count == 0)
                return;

            int index = ObjListView.SelectedIndex;
            bool scrollToEnd = ObjListView.View != null && selected.Contains(((ShowList)ObjListView.Items[^1]).Id);
            var removed = new HashSet<uint>();
            thumbnails.Clear();
            deletingObjects = true;
            try
            {
                // Legacy DAT records are addressed by position. Only truncate a contiguous suffix.
                for (int i = group.Count - 1; i >= 0; i--)
                {
                    uint id = group[i].Id;
                    if (!selected.Contains(id))
                        continue;
                    if (IsLegacy && i != group.Count - 1)
                        group[i] = CreateObject(id);
                    else
                    {
                        removed.Add(id);
                        group.RemoveAt(i);
                    }
                }
                for (int i = items.Count - 1; i >= 0; i--)
                {
                    if (removed.Contains(items[i].Id))
                        items.RemoveAt(i);
                }

                int last = ObjListView.Items.Count - 1;
                ObjListView.SelectedIndex = scrollToEnd ? last : Math.Min(index, last);
            }
            finally
            {
                deletingObjects = false;
            }
            LoadObjectSelection();
            thumbnails.Refresh(ObjListView, AnimateSelectedListItem);
            if (scrollToEnd && ObjListView.Items.Count > 0)
            {
                ObjListView.ScrollIntoView(ObjListView.Items[^1]);
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
                {
                    var scroll = Utils.FindVisualChild<ScrollViewer>(ObjListView);
                    if (scroll == null)
                        return;
                    scroll.ScrollToEnd();
                    scroll.UpdateLayout();
                    if (scroll.VerticalOffset < scroll.ScrollableHeight)
                        scroll.ScrollToEnd();
                }));
            }
            StatusBar.ShowMessage("Object successfully deleted.");
        }

        private void A_FlagIdCheck_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (CurrentObjectAppearance == null || A_FlagId.Value is not int id)
                return;

            if (id <= (ObjectMenu.SelectedIndex == 1 ? 100 : 0) || FindAppearance((uint)id) != null)
            {
                StatusBar.ShowMessage("Invalid Id, make sure the Id is unique.");
                return;
            }
            CurrentObjectAppearance.Id = (uint)id;
            RecordDraft("object ID");
            StatusBar.ShowMessage("Valid Id.");
        }

        internal void AnimateSelectedListItem(ShowList showList)
        {
            if (ObjListView.ItemContainerGenerator.ContainerFromItem(showList) is not ListViewItem container)
                return;

            showList.ClearThumbnail();
            var groupItems = ObjectGroup.Group;
            int position = ObjListView.ItemContainerGenerator.IndexFromContainer(container);
            var appearance = position >= 0 && position < groupItems.Count && groupItems[position].Id == showList.Id
                ? groupItems[position] : FindAppearance(showList.Id);
            if (appearance == null || appearance.FrameGroup.Count == 0)
                return;

            if (IsLegacy)
            {
                LoadLegacyThumbnail(showList, appearance);
                return;
            }
            showList.Exported = ExportGroup.Any(a => a.Id == showList.Id);

            var group = appearance.FrameGroup[0];
            var info = group.SpriteInfo;
            if (info == null)
                return;
            int frameCount = Math.Max(1, info.Animation?.SpritePhase.Count ?? 0);
            int x = ObjectMenu.SelectedIndex is 0 or 2 ? Math.Clamp((int)info.PatternWidth - 1, 0, 2) : 0;
            int y = ObjectMenu.SelectedIndex == 2 ? Math.Clamp((int)info.PatternHeight - 1, 0, 1) : 0;
            var ids = new uint[frameCount];
            for (int frame = 0; frame < frameCount; frame++)
            {
                int index = GetSpriteIndex(group, 0, x, y, 0, frame);
                if ((uint)index >= info.SpriteId.Count)
                    return;
                ids[frame] = info.SpriteId[index];
            }
            bool scaleInView = ScaleInView(ObjListView);
            thumbnails.Load(showList, frameCount, frame => ReadSpriteThumbnail(ids[frame], scaleInView));
        }

        private void LoadLegacyThumbnail(ShowList showList, Appearance appearance)
        {
            var snapshot = new Appearance { AppearanceType = appearance.AppearanceType };
            snapshot.FrameGroup.Add(appearance.FrameGroup[0].Clone());
            var storage = MainWindow.MainSprStorage;
            int frameCount = (int)snapshot.FrameGroup[0].SpriteInfo.PatternFrames;
            thumbnails.Load(showList, frameCount, frame =>
            {
                using var stream = LegacyAppearance.GetObjectImage(snapshot, storage, frame);
                return Utils.CreateObjectThumbnail(stream);
            });
        }

    }
}
