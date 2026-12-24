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

        private (Google.Protobuf.Collections.RepeatedField<Appearance> Group, ObservableCollection<ShowList> Items) ObjectGroup =>
            ObjectMenu.SelectedIndex switch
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
            MarkProjectChanged();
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
                        ScrollViewer scrollViewer = Utils.FindVisualChild<ScrollViewer>(ObjListView);
                        VirtualizingStackPanel panel = Utils.FindVisualChild<VirtualizingStackPanel>(ObjListView);
                        if (panel == null || scrollViewer == null)
                            return;
                        int offset = (int)panel.VerticalOffset;
                        int maxOffset = (int)panel.ViewportHeight;
                        if (ObjListView.SelectedIndex > offset + maxOffset || ObjListView.SelectedIndex < offset)
                        {
                            scrollViewer.ScrollToVerticalOffset(ObjListView.SelectedIndex);
                        }
                        break;
                    }
                }
            }

        }

        private void ObjListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ObjListView.SelectedItems.Count == 0 && e.RemovedItems.Count > 0 &&
                ObjListView.Items.Contains(e.RemovedItems[0]))
            {
                ObjListView.SelectedItem = e.RemovedItems[0];
                return;
            }

            var item = ObjListView.SelectedItem as ShowList;
            var appearance = item == null ? null : FindAppearance(item.Id);
            if (appearance == null || appearance.FrameGroup.Count == 0)
            {
                StopAnimationPreview();
                CurrentObjectAppearance = null;
                isObjectLoaded = false;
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

        private void NewObject_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var (group, items) = ObjectGroup;
            uint firstId = ObjectMenu.SelectedIndex == 1 ? 100u : 1u;
            uint id = group.Count > 0 ? group.Max(item => item.Id) + 1 : firstId;
            group.Add(CreateObject(id));
            MarkProjectChanged();
            var item = new ShowList { Id = id };
            items.Add(item);
            ObjListView.SelectedItem = item;
            ObjListView.ScrollIntoView(item);
            StatusBar.MessageQueue?.Enqueue("Object successfully created.");
        }

        private void ObjectClone_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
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
                MarkProjectChanged();
                targetList.Add(new ShowList { Id = clonedItem.Id });
            }
            ObjListView.SelectedItem = targetList[^1];
            ObjListView.ScrollIntoView(targetList[^1]);
            StatusBar.MessageQueue?.Enqueue($"Successfully duplicated {selectedItems.Count} {(selectedItems.Count == 1 ? "object" : "objects")}.");
        }

        private void DeleteObject_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var (group, items) = ObjectGroup;
            var selected = ObjListView.SelectedItems.Cast<ShowList>().ToList();
            if (selected.Count == 0)
                return;

            int index = ObjListView.SelectedIndex;
            if (IsLegacy)
            {
                // DAT records are addressed by position. Keep a blank record for a gap.
                var item = (ShowList)ObjListView.SelectedItem;
                var appearance = FindAppearance(item.Id);
                if (appearance == null)
                    return;
                if (appearance != group.Last())
                {
                    var blank = CreateObject(item.Id);
                    group[group.IndexOf(appearance)] = blank;
                    MarkProjectChanged();
                    LoadSelectedObjectAppearances(blank);
                    AnimateSelectedListItem(item);
                    StatusBar.MessageQueue?.Enqueue("Object successfully deleted.");
                    return;
                }
                selected = [item];
            }
            foreach (var item in selected)
            {
                group.Remove(FindAppearance(item.Id));
                MarkProjectChanged();
                items.Remove(item);
            }
            ObjListView.SelectedIndex = Math.Min(index, ObjListView.Items.Count - 1);

            StatusBar.MessageQueue?.Enqueue("Object successfully deleted.");
        }

        private void A_FlagIdCheck_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (CurrentObjectAppearance == null || A_FlagId.Value is not int id)
                return;

            if (id <= (ObjectMenu.SelectedIndex == 1 ? 100 : 0) || FindAppearance((uint)id) != null)
            {
                StatusBar.MessageQueue?.Enqueue("Invalid Id, make sure the Id is unique.");
                return;
            }
            CurrentObjectAppearance.Id = (uint)id;
            StatusBar.MessageQueue?.Enqueue("Valid Id.");
        }

        internal void AnimateSelectedListItem(ShowList showList)
        {
            if (ObjListView.ItemContainerGenerator.ContainerFromItem(showList) is not ListViewItem)
                return;

            showList.ClearThumbnail();
            var appearance = FindAppearance(showList.Id);
            if (appearance == null || appearance.FrameGroup.Count == 0)
                return;

            if (IsLegacy)
            {
                LoadLegacyThumbnail(showList, appearance);
                return;
            }
            showList.Exported = ExportGroup.Any(a => a.Id == showList.Id);

            var group = appearance.FrameGroup[0].Clone();
            var info = group.SpriteInfo;
            int frameCount = Math.Max(1, info.Animation?.SpritePhase.Count ?? 0);
            int x = ObjectMenu.SelectedIndex is 0 or 2 ? Math.Clamp((int)info.PatternWidth - 1, 0, 2) : 0;
            int y = ObjectMenu.SelectedIndex == 2 ? Math.Clamp((int)info.PatternHeight - 1, 0, 1) : 0;
            thumbnails.Load(showList, frameCount, frame =>
            {
                int index = GetSpriteIndex(group, 0, x, y, 0, frame);
                var stream = MainWindow.getSpriteStream((int)info.SpriteId[index]);
                return Utils.CreateObjectThumbnail(stream);
            });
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

        private void ObjListView_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (IsLegacy && Utils.FindAncestorOrSelf<ListViewItem>(e.OriginalSource as DependencyObject)?.DataContext is ShowList item)
                ClipboardManager.CopyText(item.Id.ToString(), "Object ID", StatusBar);
        }
    }
}
