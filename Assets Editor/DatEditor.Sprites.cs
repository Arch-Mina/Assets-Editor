using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tibia.Protobuf.Appearances;
using MaterialDesignThemes.Wpf;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        public static readonly List<System.Drawing.Size> SpriteSizes = [
            // standard sprite sizes across entire program
            new(32, 32), // 0
            new(32, 64), // 1
            new(64, 32), // 2
            new(64, 64), // 3

            // warning: requires client editing
            // 384 can be divided to 12 tiles that are 32x32
            // 12 can be divided by 1, 2, 3, 4, 6, and 12
            // that's 6 combinations in each dimension
            // 6 x 6 = 36 possible combinations
            // as indexing is starting from zero, 35 will be the highest spritesheet type

            // 32 x n
            new(32, 96), // 4
            new(32, 128), // 5
            new(32, 192), // 6
            new(32, 384), // 7

            // 64 x n
            new(64, 96), // 8
            new(64, 128), // 9
            new(64, 192), // 10
            new(64, 384), // 11

            // 96 x n
            new(96, 32), // 12
            new(96, 64), // 13
            new(96, 96), // 14
            new(96, 128), // 15
            new(96, 192), // 16
            new(96, 384), // 17

            // 128 x n
            new(128, 32), // 18
            new(128, 64), // 19
            new(128, 96), // 20
            new(128, 128), // 21
            new(128, 192), // 22
            new(128, 384), // 23

            // 192 x n
            new(192, 32), // 24
            new(192, 64), // 25
            new(192, 96), // 26
            new(192, 128), // 27
            new(192, 192), // 28
            new(192, 384), // 29

            // 384 x n
            new(384, 32), // 30
            new(384, 64), // 31
            new(384, 96), // 32
            new(384, 128), // 33
            new(384, 192), // 34
            new(384, 384), // 35
        ];

        public const int SprSheetWidth = 384;
        public const int SprSheetHeight = 384;

        public readonly struct SpriteLayout
        {
            public int SpriteSizeX { get; }
            public int SpriteSizeY { get; }
            public int Cols { get; }
            public int Rows { get; }

            public SpriteLayout(int spriteSizeX, int spriteSizeY, int cols, int rows)
            {
                SpriteSizeX = spriteSizeX;
                SpriteSizeY = spriteSizeY;
                Cols = cols;
                Rows = rows;
            }
        }

        public static SpriteLayout GetSpriteLayout(int spriteType)
        {
            if ((uint)spriteType >= (uint)SpriteSizes.Count)
                spriteType = 0; // fallback to 32x32

            var singleSpriteSize = SpriteSizes[spriteType];
            int spriteSizeX = singleSpriteSize.Width;
            int spriteSizeY = singleSpriteSize.Height;
            int cols = SprSheetWidth / spriteSizeX;
            int rows = SprSheetHeight / spriteSizeY;
            return new(spriteSizeX, spriteSizeY, cols, rows);
        }

        public static int GetSpriteIndex(FrameGroup frameGroup, int layers, int patternX, int patternY, int patternZ, int frames)
        {
            var spriteInfo = frameGroup.SpriteInfo;
            int index = 0;

            if (spriteInfo.Animation?.SpritePhase.Count > 0)
                index = frames % spriteInfo.Animation.SpritePhase.Count;
            index = index * (int)spriteInfo.PatternDepth + patternZ;
            index = index * (int)spriteInfo.PatternHeight + patternY;
            index = index * (int)spriteInfo.PatternWidth + patternX;
            index = index * (int)spriteInfo.Layers + layers;
            return index;
        }

        private int CurrentSprDir = 2;
        private bool isUpdatingFrame;
        public ObservableCollection<Box> BoundingBoxList = [];

        private int CurrentGroupIndex { get; set; }
        private SpriteInfo CurrentSpriteInfo => CurrentObjectAppearance.FrameGroup[CurrentGroupIndex].SpriteInfo;

        private void ChangeGroupType(int group)
        {
            StopAnimationPreview();
            isObjectLoaded = false;
            var info = CurrentObjectAppearance.FrameGroup[group].SpriteInfo;
            CurrentGroupIndex = group;
            int count = CurrentObjectAppearance.FrameGroup.Count;
            bool outfit = IsOutfitsMenuOpened();
            A_SprGroups.Maximum = Math.Max(count, outfit ? 2 : byte.MaxValue);
            A_SprGroups.Value = count;
            SprGroupSlider.Maximum = count - 1;
            SprGroupSlider.Value = group;
            PreviewGroup.Maximum = count;
            PreviewGroup.Value = group + 1;
            PreviewGroup.IsEnabled = count > 1;
            if (IsLegacy)
            {
                A_SprWidth.Value = (int)info.PatternWidth;
                A_SprHeight.Value = (int)info.PatternHeight;
                A_SprLayers.Value = (int)info.PatternLayers;
                A_SprPaternX.Value = (int)info.PatternX;
                A_SprPaternY.Value = (int)info.PatternY;
                A_SprPaternZ.Value = (int)info.PatternZ;
                A_SprAnimation.Value = (int)info.PatternFrames;
            }
            else
            {
                A_SprLayers.Value = (int)info.Layers;
                A_SprPaternX.Value = (int)info.PatternWidth;
                A_SprPaternY.Value = (int)info.PatternHeight;
                A_SprPaternZ.Value = (int)info.PatternDepth;
                A_SprAnimation.Value = Math.Max(1, info.Animation?.SpritePhase.Count ?? 0);
                A_SprOpaque.IsChecked = info.IsOpaque;
            }
            LoadBounds(info);

            CurrentSprDir = 2;
            ButtonProgressAssist.SetIsIndicatorVisible(SprUpArrow, false);
            ButtonProgressAssist.SetIsIndicatorVisible(SprRightArrow, false);
            ButtonProgressAssist.SetIsIndicatorVisible(SprDownArrow, true);
            ButtonProgressAssist.SetIsIndicatorVisible(SprLeftArrow, false);
            SprGroupType.Content = group == 1 || CurrentObjectAppearance.FrameGroup[group].FixedFrameGroup == FIXED_FRAME_GROUP.OutfitMoving
                ? "Walking" : "Idle";
            UpdateSpriteControls(info);
            isObjectLoaded = true;
            ForceSliderChange();
        }

        private void UpdateSpriteControls(SpriteInfo info)
        {
            SprBlendLayer.IsEnabled = A_SprLayers.Value > 1;
            SprMount.IsEnabled = A_SprPaternZ.Value > 1;
            bool outfit = IsOutfitsMenuOpened();
            UpdateTextureHints();
            SprBlendLayer.Visibility = outfit ? Visibility.Visible : Visibility.Collapsed;
            SprMount.Visibility = outfit && (!IsLegacy || loadedVersion.UsePatternZ) ? Visibility.Visible : Visibility.Collapsed;
            PreviewSelectors.Visibility = outfit ? Visibility.Collapsed : Visibility.Visible;
            PreviewLayer.Maximum = Math.Max(1, A_SprLayers.Value ?? 1);
            PreviewFloor.Maximum = Math.Max(1, A_SprPaternZ.Value ?? 1);
            PreviewLayer.Value = Math.Clamp(PreviewLayer.Value ?? 1, 1, PreviewLayer.Maximum.Value);
            PreviewFloor.Value = Math.Clamp(PreviewFloor.Value ?? 1, 1, PreviewFloor.Maximum.Value);
            SprAllLayers.IsEnabled = PreviewLayer.Maximum > 1;
            FlattenLayers.IsEnabled = CurrentObjectAppearance.FrameGroup.Any(group =>
                (IsLegacy ? group.SpriteInfo?.PatternLayers : group.SpriteInfo?.Layers) > 1);
            PreviewLayer.IsEnabled = SprAllLayers.IsEnabled && SprAllLayers.IsChecked != true;
            PreviewFloor.IsEnabled = PreviewFloor.Maximum > 1;
            SprAddonSlider.IsEnabled = A_SprPaternY.Value > 1;
            SprBlendLayers.IsEnabled = A_SprLayers.Value > 1;
            SprFramesSlider.Maximum = Math.Max(0, A_SprAnimation.Value.GetValueOrDefault() - 1);
            var animation = info.Animation;
            var animated = animation?.SpritePhase.Count > 1;
            AnimationTab.IsEnabled = animated;
            RefreshFrameList();
            SprDefaultPhase.Value = (int)(animation?.DefaultStartPhase ?? 0);
            SprLoopCount.Value = (int)(animation?.LoopCount ?? 0);
            SprSynchronized.IsChecked = IsLegacy
                ? animation?.AnimationMode == ANIMATION_ANIMATION_MODE.AnimationSynchronized
                : animation?.Synchronized == true;
            SprRandomPhase.IsChecked = animation?.RandomStartPhase == true;
            SprLoopType.SelectedIndex = animation?.HasLoopType == true ? animation.LoopType switch
            {
                ANIMATION_LOOP_TYPE.Pingpong => 0,
                ANIMATION_LOOP_TYPE.Infinite => 1,
                ANIMATION_LOOP_TYPE.Counted => 2,
                _ => -1
            } : -1;
        }

        private void UpdateTextureHints()
        {
            int category = ObjectMenu.SelectedIndex;
            bool outfit = IsOutfitsMenuOpened();
            bool mapPattern = category is 1 or 2;
            GroupsHint.Visibility = outfit ? Visibility.Visible : Visibility.Collapsed;
            LayersHint.Visibility = outfit || category == 2 ? Visibility.Visible : Visibility.Collapsed;
            PatternWidthHint.Visibility = PatternHeightHint.Visibility = PatternDepthHint.Visibility =
                outfit || mapPattern ? Visibility.Visible : Visibility.Collapsed;

            LayersHint.ToolTip = outfit
                ? "Layer 2 is the blend layer used to color the outfit."
                : "With one layer, the effect is drawn above the player. With two layers, layer 1 is drawn below the player and layer 2 above.";
            PatternWidthHint.ToolTip = outfit
                ? "Number of directions the outfit can face."
                : "The map X coordinate selects the horizontal pattern variant.";
            PatternHeightHint.ToolTip = outfit
                ? "Base outfit + number of addons available."
                : "The map Y coordinate selects the vertical pattern variant.";
            PatternDepthHint.ToolTip = outfit
                ? "Outfit states: 1 = base, 2 = mounted."
                : "The map Z coordinate (floor) selects the depth variant.";
        }

        private void A_Texture_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (!isObjectLoaded || e.NewValue is not int value)
                return;

            if (sender == A_SprGroups)
            {
                var groups = CurrentObjectAppearance.FrameGroup;
                if (value < 1 || value > A_SprGroups.Maximum)
                    return;
                int selected = CurrentGroupIndex;
                if (value < groups.Count)
                {
                    groups.RemoveAt(selected);
                    while (groups.Count > value)
                        groups.RemoveAt(groups.Count - 1);
                    selected = Math.Min(selected, groups.Count - 1);
                }
                else if (value == 2 && groups.Count == 1 && IsOutfitsMenuOpened())
                {
                    groups[0].FixedFrameGroup = FIXED_FRAME_GROUP.OutfitIdle;
                    var moving = groups[0].Clone();
                    moving.FixedFrameGroup = FIXED_FRAME_GROUP.OutfitMoving;
                    groups.Add(moving);
                    if (IsModern)
                    {
                        groups[0].Id = (uint)FIXED_FRAME_GROUP.OutfitIdle;
                        moving.Id = (uint)FIXED_FRAME_GROUP.OutfitMoving;
                    }
                    selected = 1;
                }
                else if (value > groups.Count && !IsOutfitsMenuOpened() && IsModern)
                {
                    var source = groups[selected];
                    var ids = groups.Select(group => group.Id).ToHashSet();
                    uint id = 0;
                    while (groups.Count < value)
                    {
                        while (ids.Contains(id))
                            id++;
                        var copy = source.Clone();
                        copy.Id = id++;
                        groups.Add(copy);
                    }
                    selected = groups.Count - 1;
                }
                else
                    return;

                ChangeGroupType(selected);
                RecordDraft();
                return;
            }

            var info = CurrentSpriteInfo;
            if (sender == A_SprBounding)
            {
                if (IsLegacy)
                    info.PatternSize = (uint)value;
                else if (value == 0)
                    info.ClearBoundingSquare();
                else
                    info.BoundingSquare = (uint)value;
                DrawBounds();
                RecordDraft();
                return;
            }

            var group = CurrentObjectAppearance.FrameGroup[CurrentGroupIndex];
            var next = info.Clone();
            if (IsLegacy)
            {
                if (sender == A_SprWidth) next.PatternWidth = (uint)value;
                if (sender == A_SprHeight) next.PatternHeight = (uint)value;
                if (sender == A_SprLayers) next.PatternLayers = (uint)value;
                if (sender == A_SprPaternX) next.PatternX = (uint)value;
                if (sender == A_SprPaternY) next.PatternY = (uint)value;
                if (sender == A_SprPaternZ) next.PatternZ = (uint)value;
                if (sender == A_SprAnimation) next.PatternFrames = (uint)value;
            }
            else
            {
                if (sender == A_SprLayers) next.Layers = (uint)value;
                if (sender == A_SprPaternX) next.PatternWidth = (uint)value;
                if (sender == A_SprPaternY) next.PatternHeight = (uint)value;
                if (sender == A_SprPaternZ) next.PatternDepth = (uint)value;
            }

            if (sender == A_SprAnimation)
            {
                if (value == 1)
                    next.Animation = null;
                else
                {
                    next.Animation ??= new SpriteAnimation
                    {
                        AnimationMode = ANIMATION_ANIMATION_MODE.AnimationAsynchronized,
                        DefaultStartPhase = 0,
                        LoopType = ANIMATION_LOOP_TYPE.Infinite
                    };
                    uint duration = ObjectMenu.SelectedIndex switch
                    {
                        0 => 300,
                        1 => 500,
                        3 => 75,
                        _ => 100
                    };
                    var phases = next.Animation.SpritePhase;
                    while (phases.Count < value)
                        phases.Add(new SpritePhase { DurationMin = duration, DurationMax = duration });
                    while (phases.Count > value)
                        phases.RemoveAt(phases.Count - 1);
                    if (next.Animation.DefaultStartPhase >= value)
                        next.Animation.DefaultStartPhase = 0;
                }
            }

            try
            {
                ResizeTexture(group, next);
            }
            catch (Exception ex)
            {
                isObjectLoaded = false;
                ((Xceed.Wpf.Toolkit.IntegerUpDown)sender).Value = (int?)e.OldValue;
                isObjectLoaded = true;
                StatusBar.ShowMessage($"Unable to resize texture. {ex.Message}");
                return;
            }

            StopAnimationPreview();
            isObjectLoaded = false;
            group.SpriteInfo = next;
            UpdateSpriteControls(next);
            isObjectLoaded = true;
            InternalUpdateThingPreview();
            RecordDraft();
        }

        private void SprGroupSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (isObjectLoaded && !isUpdatingFrame && IsOutfitsMenuOpened())
                ChangeGroupType((int)SprGroupSlider.Value);
        }

        private void PreviewGroup_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (isObjectLoaded && !IsOutfitsMenuOpened() && e.NewValue is int number &&
                number >= 1 && number <= CurrentObjectAppearance.FrameGroup.Count)
                ChangeGroupType(number - 1);
        }

        private void ChangeDirection(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            Button _dir = (Button)sender;

            CurrentSprDir = int.Parse(_dir.Uid);
            InternalUpdateThingPreview();
            ButtonProgressAssist.SetIsIndicatorVisible(SprUpArrow, false);
            ButtonProgressAssist.SetIsIndicatorVisible(SprRightArrow, false);
            ButtonProgressAssist.SetIsIndicatorVisible(SprDownArrow, false);
            ButtonProgressAssist.SetIsIndicatorVisible(SprLeftArrow, false);
            ButtonProgressAssist.SetIsIndicatorVisible(_dir, true);
        }

        private void BoxPerDirection_RowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
        {
            if (e.EditAction != DataGridEditAction.Commit || restoringDraft)
                return;
            var target = CurrentSpriteInfo;
            // RowEditEnding runs before the binding group finishes writing the edited values.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                if (!isObjectLoaded || target != CurrentSpriteInfo)
                    return;
                SaveBoundsTable(target);
            }));
        }

        private void SprOpaque_Click(object sender, RoutedEventArgs e) {
            if (isObjectLoaded)
                CurrentSpriteInfo.IsOpaque = A_SprOpaque.IsChecked == true;
            RecordDraft();
        }

        private void BoxPerDirection_Delete(object sender, RoutedEventArgs e)
        {
            if (BoxPerDirection.SelectedItem is Box box)
            {
                BoundingBoxList.Remove(box);
                SaveBoundsTable(CurrentSpriteInfo);
            }
        }
    }
}
