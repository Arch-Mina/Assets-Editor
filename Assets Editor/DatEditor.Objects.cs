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

        private void FillObjectGaps(int category)
        {
            var (group, items) = GroupAt(category);
            if (IsLegacy || group.Count < 2)
                return;

            var sorted = group.OrderBy(item => item.Id).ToArray();
            var type = AppearanceTypeFor(category);
            long nextId = sorted[0].Id;
            long span = sorted[^1].Id - nextId + 1;
            if (span > int.MaxValue)
            {
                StatusBar.ShowMessage("Object ID range exceeds the supported list size.");
                return;
            }
            if (span == sorted.Length && group.SequenceEqual(sorted))
                return;

            group.Clear();
            bool updateRows = items.Count > 0;
            foreach (var appearance in sorted)
            {
                for (; nextId < appearance.Id; nextId++)
                {
                    uint id = (uint)nextId;
                    group.Add(new Appearance { Id = id, AppearanceType = type });
                    if (updateRows)
                        items.Add(new ShowList { Id = id });
                }
                group.Add(appearance);
                nextId = (long)appearance.Id + 1;
            }
        }

        internal void ReplaceImportedAppearance(Appearance replacement)
        {
            var (group, _) = ObjectGroup;
            replacement.Id = ReplaceObjectAppearance.Id;
            group[group.IndexOf(ReplaceObjectAppearance)] = replacement;

            ReplaceObjectAppearance = null;
            LoadSelectedObjectAppearances(replacement);
            thumbnails.Remove((ShowList)ObjListView.SelectedItem);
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
            UpdateObjectHover(null);
            thumbnails.Suspend();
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
            {
                UpdateShowList(ObjectMenu.SelectedIndex);
                RefreshSoundTab();
            }
        }

        private void ObjListView_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (HoverOnly && e.VerticalChange != 0)
            {
                UpdateObjectHover(null);
                if (ObjListView.IsMouseOver)
                    UpdateObjectHover(AssetAt(ObjListView.InputHitTest(Mouse.GetPosition(ObjListView))));
            }
            thumbnails.Refresh(ObjListView, AnimateSelectedListItem);
        }

        private void ObjListViewSelectedIndex_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (ObjListView.IsLoaded && e.NewValue is int id &&
                (ObjListView.SelectedItem is not ShowList selected || selected.Id != id))
            {
                foreach (ShowList item in ObjListView.Items)
                {
                    if (item.Id == id)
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
            LoadObjectSelection();
        }

        private void LoadObjectSelection()
        {
            var item = ObjListView.SelectedItem as ShowList;
            int count = ObjListView.SelectedItems.Count;
            ObjectSaveCounter.Badge = count > 1 ? count : null;
            ObjectSave.ToolTip = count > 1 ? $"Save changes to {count} objects" : "Save Changes";
            ObjectSave.IsEnabled = count > 0;
            Tab1.IsEnabled = count > 0;
            batchBaseline = null;
            var appearance = item == null ? null : FindAppearance(item.Id);
            RefreshSoundTab();
            if (appearance == null)
            {
                StopAnimationPreview();
                CurrentObjectAppearance = null;
                RefreshFrameList();
                TemplateSourceChanged?.Invoke(this, EventArgs.Empty);
                Tab1.Header = "AppearanceFlags (id: none)";
                FillObjectIds.IsEnabled = false;
                loadedAppearance = null;
                isObjectLoaded = false;
                ResetDraftHistory();
                SpriteViewerGrid.Children.Clear();
                TexturePreview.Source = null;
                BlendOptions.Visibility = Visibility.Collapsed;
                return;
            }

            var outfit = IsOutfitsMenuOpened();
            SprUpArrow.Visibility = SprDownArrow.Visibility = SprLeftArrow.Visibility = SprRightArrow.Visibility =
                outfit ? Visibility.Visible : Visibility.Hidden;
            OutfitOptions.Visibility = outfit ? Visibility.Visible : Visibility.Collapsed;
            bool showGroups = !IsLegacy || outfit && MainWindow.GetCurrentPreset()?.FrameGroups == true;
            GroupCountRow.Visibility = showGroups ? Visibility.Visible : Visibility.Collapsed;
            GroupSelector.Visibility = showGroups && outfit ? Visibility.Visible : Visibility.Collapsed;
            PreviewGroupSelector.Visibility = showGroups && !outfit ? Visibility.Visible : Visibility.Collapsed;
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
            TemplateSourceChanged?.Invoke(this, EventArgs.Empty);
            // Only the editable draft needs a sprite slot. The project entry stays empty until saved.
            if (CurrentObjectAppearance.FrameGroup.Count == 0)
            {
                CurrentObjectAppearance.FrameGroup.Add(CreateObject(appearance.Id).FrameGroup[0]);
                CurrentObjectAppearance.Flags ??= new();
            }
            LoadCurrentObjectAppearances();
            if (ObjListView.SelectedItems.Count > 1)
                LoadBatchFlags();
            hasPropertyChanges = false;
            ChangeGroupType(0);
            ResetDraftHistory();
        }

        private static APPEARANCE_TYPE AppearanceTypeFor(int category) => category switch
        {
            0 => APPEARANCE_TYPE.AppearanceOutfit,
            1 => APPEARANCE_TYPE.AppearanceObject,
            2 => APPEARANCE_TYPE.AppearanceEffect,
            3 => APPEARANCE_TYPE.AppearanceMissile,
            _ => throw new InvalidOperationException()
        };

        // Draft slots are editable even when the project has no frame group.
        // This marker is outside the catalog range and must never be saved.
        private const uint EmptyDraftSlot = uint.MaxValue;

        private Appearance CreateObject(uint id)
        {
            var type = AppearanceTypeFor(ObjectMenu.SelectedIndex);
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
            info.SpriteId.Add(IsLegacy ? 0u : EmptyDraftSlot);
            var appearance = new Appearance { Id = id, AppearanceType = type, Flags = new() };
            appearance.FrameGroup.Add(new FrameGroup
            {
                SpriteInfo = info,
                FixedFrameGroup = IsOutfitsMenuOpened() ? FIXED_FRAME_GROUP.OutfitIdle : FIXED_FRAME_GROUP.ObjectInitial
            });
            return appearance;
        }

        private void ShowConversionDialog(FrameworkElement source)
        {
            var categories = new ComboBox
            {
                ItemsSource = new[] { "Outfit", "Item", "Effect", "Missile" },
                SelectedIndex = ObjectMenu.SelectedIndex == 0 ? 1 : 0,
                Margin = new Thickness(0, 0, 0, 18)
            };
            var dialog = new Window
            {
                Owner = Window.GetWindow(source) ?? this,
                Title = "Convert to...",
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Style = (Style)FindResource("EditorWindow")
            };
            var ok = new Button { Content = "OK", IsDefault = true, Width = 90 };
            ok.Click += (_, _) => dialog.DialogResult = true;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            var cancel = new Button { Content = "Cancel", IsCancel = true, Width = 90, Margin = new Thickness(10, 0, 0, 0) };
            cancel.Click += (_, _) => dialog.DialogResult = false;
            buttons.Children.Add(cancel);
            var content = new StackPanel { Margin = new Thickness(20), Width = 250 };
            content.Children.Add(categories);
            var move = new RadioButton { Content = "Move", IsChecked = MainWindow.SettingsList.MoveOnConversion };
            var copy = new RadioButton
            {
                Content = "Copy",
                IsChecked = !MainWindow.SettingsList.MoveOnConversion,
                Margin = new Thickness(0, 8, 0, 18)
            };
            content.Children.Add(move);
            content.Children.Add(copy);
            content.Children.Add(buttons);
            dialog.Content = content;
            if (dialog.ShowDialog() != true)
                return;

            MainWindow.SettingsList.MoveOnConversion = move.IsChecked == true;
            if (categories.SelectedIndex != ObjectMenu.SelectedIndex)
                ConvertObjects(categories.SelectedIndex, move.IsChecked == true);
        }

        private void ConvertObjects(int category, bool move)
        {
            var selected = ObjListView.SelectedItems.Cast<ShowList>().Select(row => row.Id).ToHashSet();
            var originals = ObjectGroup.Group.Where(item => selected.Contains(item.Id)).ToArray();
            if (originals.Length == 0)
                return;

            var (group, items) = GroupAt(category);
            uint id = group.Count == 0 ? (category == 1 ? 100u : 1u) : group.Max(item => item.Id) + 1;
            using var edit = BeginProjectEdit(move ? "move objects" : "copy objects", allGroups: true);
            foreach (var original in originals)
            {
                var copy = original.Clone();
                copy.Id = id++;
                copy.AppearanceType = AppearanceTypeFor(category);
                Utils.OnAppearanceCloned(original, ref copy);
                if (copy.FrameGroup.Count > 0)
                {
                    if (category != 0)
                        copy.FrameGroup[0].FixedFrameGroup = FIXED_FRAME_GROUP.ObjectInitial;
                    else
                        copy.FrameGroup[0].FixedFrameGroup = FIXED_FRAME_GROUP.OutfitIdle;
                }
                group.Add(copy);
                items.Add(new ShowList { Id = copy.Id });
            }
            if (move)
                DeleteFromCurrentList(selected);
            StatusBar.ShowMessage($"{(move ? "Moved" : "Copied")} {originals.Length} object(s).");
        }

        private void NewObject_Click(object sender, RoutedEventArgs e)
        {
            using var edit = BeginProjectEdit("create object");
            var (group, items) = ObjectGroup;
            uint firstId = ObjectMenu.SelectedIndex == 1 ? 100u : 1u;
            uint id = group.Count > 0 ? group.Max(item => item.Id) + 1 : firstId;
            var created = CreateObject(id);
            if (IsModern) created.FrameGroup.Clear();
            group.Add(created);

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
            var selected = ObjListView.SelectedItems.Cast<ShowList>().Select(item => item.Id).ToHashSet();
            if (selected.Count == 0)
                return;

            DeleteFromCurrentList(selected);
            StatusBar.ShowMessage("Object successfully deleted.");
        }

        private void DeleteFromCurrentList(HashSet<uint> selected)
        {
            int index = ObjListView.SelectedIndex;
            bool scrollToEnd = ObjListView.View != null && selected.Contains(((ShowList)ObjListView.Items[^1]).Id);
            foreach (ShowList item in ObjListView.SelectedItems)
                thumbnails.Remove(item);
            deletingObjects = true;
            try
            {
                RemoveObjects(selected);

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
        }

        private Appearance CreateVacantObject(uint id) => IsLegacy
            ? CreateObject(id)
            : new Appearance { Id = id, AppearanceType = AppearanceTypeFor(ObjectMenu.SelectedIndex) };

        private void RemoveObjects(HashSet<uint> selected)
        {
            var (group, items) = ObjectGroup;
            var removed = new HashSet<uint>();
            // Only truncate a contiguous suffix. Keep the IDs of all other records.
            uint lastId = group.Max(item => item.Id);
            for (int i = group.Count - 1; i >= 0; i--)
            {
                uint id = group[i].Id;
                if (!selected.Contains(id))
                    continue;
                if (id != lastId)
                    group[i] = CreateVacantObject(id);
                else
                {
                    removed.Add(id);
                    group.RemoveAt(i);
                    lastId--;
                }
            }
            for (int i = items.Count - 1; i >= 0; i--)
                if (removed.Contains(items[i].Id))
                    items.RemoveAt(i);
        }

        internal void AnimateSelectedListItem(ShowList showList)
        {
            if (ObjListView.ItemContainerGenerator.ContainerFromItem(showList) is not ListViewItem container)
                return;

            var groupItems = ObjectGroup.Group;
            int position = ObjListView.ItemContainerGenerator.IndexFromContainer(container);
            var appearance = position >= 0 && position < groupItems.Count && groupItems[position].Id == showList.Id
                ? groupItems[position] : FindAppearance(showList.Id);
            if (appearance == null || appearance.FrameGroup.Count == 0 || appearance.FrameGroup[0].SpriteInfo == null)
            {
                thumbnails.Remove(showList);
                return;
            }

            if (!IsLegacy)
                showList.Exported = ExportGroup.Any(a => a.Id == showList.Id);
            var group = appearance.FrameGroup[0];
            int frames = ThumbnailFrameCount(group.SpriteInfo);
            if (HoverOnly && (hoveredObject != showList || hoverTimer.IsEnabled))
                frames = 1;
            thumbnails.Load(showList, frames, CreateThumbnailReader(appearance, group, frames));
        }

        private int ThumbnailFrameCount(SpriteInfo info) => IsLegacy
            ? (int)info.PatternFrames : Math.Max(1, info.Animation?.SpritePhase.Count ?? 0);

        // Capture the selected group and category before the thumbnail workers run.
        private Func<int, System.Windows.Media.Imaging.BitmapSource?> CreateThumbnailReader(
            Appearance appearance, FrameGroup group, int? frames = null)
        {
            if (IsLegacy)
            {
                var snapshot = new Appearance { AppearanceType = appearance.AppearanceType };
                snapshot.FrameGroup.Add(group.Clone());
                var storage = MainWindow.MainSprStorage;
                return frame =>
                {
                    using var stream = LegacyAppearance.GetObjectImage(snapshot, storage, frame);
                    return Utils.CreateObjectThumbnail(stream);
                };
            }

            return CreateModernThumbnailReader(group, ObjectMenu.SelectedIndex, ScaleInView(ObjListView), frames);
        }

        private Func<int, System.Windows.Media.Imaging.BitmapSource?> CreateModernThumbnailReader(
            FrameGroup group, int category, bool scaleInView, int? frames = null)
        {
            var info = group.SpriteInfo;
            int x = category is 0 or 2 ? Math.Clamp((int)info.PatternWidth - 1, 0, 2) : 0;
            int y = category == 2 ? Math.Clamp((int)info.PatternHeight - 1, 0, 1) : 0;
            int layers = category == 0 ? 1 : Math.Max(1, (int)info.Layers);
            int frameCount = frames ?? ThumbnailFrameCount(info);
            var ids = new uint[frameCount][];
            for (int frame = 0; frame < frameCount; frame++)
            {
                int index = GetSpriteIndex(group, 0, x, y, 0, frame);
                if (index < 0 || index > info.SpriteId.Count - layers)
                    continue;
                ids[frame] = new uint[layers];
                for (int layer = 0; layer < layers; layer++)
                    ids[frame][layer] = info.SpriteId[index + layer];
            }
            return frame => ids[frame] == null ? null : ReadObjectThumbnail(ids[frame], scaleInView);
        }

        internal void LoadAppearanceThumbnail(ObjectThumbnails previews, ShowList row, FrameGroup group, int category)
        {
            if (group.SpriteInfo != null)
                previews.Load(row, ThumbnailFrameCount(group.SpriteInfo), CreateModernThumbnailReader(group, category, true));
        }

    }
}
