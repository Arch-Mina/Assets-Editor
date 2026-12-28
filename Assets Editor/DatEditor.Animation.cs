using System;
using System.Windows;
using System.Windows.Controls;
using MaterialDesignThemes.Wpf;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        private readonly System.Windows.Threading.DispatcherTimer animationPreviewTimer = new();
        private int animationPreviewDirection = 1;
        private bool isAdvancingAnimationPreview;
        private void SprFramesSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (isUpdatingFrame || !isObjectLoaded)
                return;

            InternalUpdateThingPreview();
            HighlightFrame((int)e.OldValue, (int)e.NewValue);
            if (animationPreviewTimer.IsEnabled && !isAdvancingAnimationPreview)
                RestartAnimationPreviewTimer();
        }

        private SpriteAnimation GetCurrentAnimation()
        {
            if (!isObjectLoaded || CurrentObjectAppearance == null)
                return null;

            int groupIndex = CurrentGroupIndex;
            if (groupIndex < 0 || groupIndex >= CurrentObjectAppearance.FrameGroup.Count)
                return null;

            return CurrentObjectAppearance.FrameGroup[groupIndex].SpriteInfo.Animation;
        }

        private void UpdateAnimationPreviewAvailability(SpriteAnimation animation)
        {
            bool canPlay = animation != null && animation.SpritePhase.Count > 1;
            SprAnimationPlayPauseButton.IsEnabled = canPlay;
            if (!canPlay)
                StopAnimationPreview();
        }

        private void SprAnimationPlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (animationPreviewTimer.IsEnabled)
            {
                animationPreviewTimer.Stop();
                SprAnimationIcon.Kind = PackIconKind.Play;
                return;
            }

            var animation = GetCurrentAnimation();
            if (animation == null || animation.SpritePhase.Count < 2)
                return;

            if (SprFramesSlider.Value < 0 || SprFramesSlider.Value >= animation.SpritePhase.Count)
                SprFramesSlider.Value = 0;

            SprAnimationIcon.Kind = PackIconKind.Pause;
            RestartAnimationPreviewTimer();
        }

        private void StopAnimationPreview()
        {
            animationPreviewTimer.Stop();
            animationPreviewDirection = 1;
            SprAnimationIcon.Kind = PackIconKind.Play;
        }

        private void RestartAnimationPreviewTimer()
        {
            var animation = GetCurrentAnimation();
            if (animation == null || animation.SpritePhase.Count < 2)
            {
                StopAnimationPreview();
                return;
            }

            int frameIndex = Math.Clamp((int)SprFramesSlider.Value, 0, animation.SpritePhase.Count - 1);
            var phase = animation.SpritePhase[frameIndex];
            long minimumDuration = phase.HasDurationMin
                ? phase.DurationMin
                : phase.HasDurationMax ? phase.DurationMax : 30;
            long maximumDuration = phase.HasDurationMax ? phase.DurationMax : minimumDuration;
            if (maximumDuration < minimumDuration)
                (minimumDuration, maximumDuration) = (maximumDuration, minimumDuration);

            long duration = Random.Shared.NextInt64(minimumDuration, maximumDuration + 1);
            if (IsOutfitsMenuOpened() && CurrentGroupIndex > 0 && A_FlagAnimateAlways.IsChecked != true)
                duration = Math.Max(1, duration / 3);
            animationPreviewTimer.Stop();
            animationPreviewTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, duration));
            animationPreviewTimer.Start();
        }

        private void AnimationPreviewTimer_Tick(object sender, EventArgs e)
        {
            var animation = GetCurrentAnimation();
            if (animation == null || animation.SpritePhase.Count < 2)
            {
                StopAnimationPreview();
                return;
            }

            int frameCount = animation.SpritePhase.Count;
            int currentFrame = Math.Clamp((int)SprFramesSlider.Value, 0, frameCount - 1);
            int nextFrame;
            if (IsModern && animation.HasLoopType && animation.LoopType == ANIMATION_LOOP_TYPE.Pingpong)
            {
                if (animationPreviewDirection > 0 && currentFrame == frameCount - 1)
                    animationPreviewDirection = -1;
                else if (animationPreviewDirection < 0 && currentFrame == 0)
                    animationPreviewDirection = 1;

                nextFrame = currentFrame + animationPreviewDirection;
            }
            else
            {
                nextFrame = (currentFrame + 1) % frameCount;
            }

            isAdvancingAnimationPreview = true;
            try
            {
                SprFramesSlider.Value = nextFrame;
            }
            finally
            {
                isAdvancingAnimationPreview = false;
            }
            RestartAnimationPreviewTimer();
        }

        private readonly ObjectThumbnails frameThumbnails = new();

        private sealed record FrameRow(int Number, ShowList Thumbnail, SpritePhase? Phase, bool CanEdit)
            : System.ComponentModel.INotifyPropertyChanged
        {
            public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
            public bool IsCurrent { get; private set; }

            public void SetCurrent(bool current)
            {
                IsCurrent = current;
                PropertyChanged?.Invoke(this, new(nameof(IsCurrent)));
            }

            public int? Minimum => Phase == null ? null : (int)Math.Min(Phase.DurationMin, int.MaxValue);
            public int? Maximum => Phase == null ? null : (int)Math.Min(Phase.DurationMax, int.MaxValue);
        }

        private void RefreshFrameList()
        {
            frameThumbnails.Clear();
            if (CurrentObjectAppearance == null || CurrentGroupIndex >= CurrentObjectAppearance.FrameGroup.Count)
            {
                FrameList.ItemsSource = null;
                return;
            }

            var group = CurrentObjectAppearance.FrameGroup[CurrentGroupIndex];
            var phases = group.SpriteInfo.Animation?.SpritePhase;
            bool editable = !IsLegacy || MainWindow.GetCurrentPreset()?.FrameDurations == true;
            string label = IsOutfitsMenuOpened() ? $" – {SprGroupType.Content}" : "";
            SpriteFrameAnimationGroup.Header = $"Frames (Group {CurrentGroupIndex + 1}{label})";
            SprApplyForAll.IsEnabled = editable && phases?.Count > 1;
            var read = CreateThumbnailReader(CurrentObjectAppearance, group);
            var rows = new FrameRow[ThumbnailFrameCount(group.SpriteInfo)];
            for (int i = 0; i < rows.Length; i++)
            {
                int frame = i;
                var phase = phases != null && frame < phases.Count ? phases[frame] : null;
                var thumbnail = new ShowList { Id = CurrentObjectAppearance.Id };
                rows[frame] = new FrameRow(frame + 1, thumbnail, phase, editable && phase != null);
                frameThumbnails.Load(thumbnail, 1, _ => read(frame));
            }
            FrameList.ItemsSource = rows;
            HighlightFrame(-1, (int)SprFramesSlider.Value);
        }

        private void HighlightFrame(int previous, int current)
        {
            if (FrameList?.ItemsSource is not FrameRow[] rows)
                return;
            if (previous >= 0 && previous < rows.Length)
                rows[previous].SetCurrent(false);
            if (current >= 0 && current < rows.Length)
                rows[current].SetCurrent(true);
        }

        private void FrameRow_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ClickCount != 2 || !isObjectLoaded ||
                sender is not FrameworkElement { DataContext: FrameRow row })
                return;

            StopAnimationPreview();
            SprFramesSlider.Value = row.Number - 1;
            e.Handled = true;
        }

        private void FrameMinimumChanged(object sender, RoutedPropertyChangedEventArgs<object> e) =>
            ChangeFrameDuration(sender, e.NewValue, minimum: true);

        private void FrameMaximumChanged(object sender, RoutedPropertyChangedEventArgs<object> e) =>
            ChangeFrameDuration(sender, e.NewValue, minimum: false);

        private void ChangeFrameDuration(object sender, object value, bool minimum)
        {
            if (sender is not FrameworkElement { DataContext: FrameRow { CanEdit: true } row } ||
                value is not int duration || duration < 0 || !isObjectLoaded)
                return;
            var animation = GetCurrentAnimation();
            int index = row.Number - 1;
            if (animation == null || index >= animation.SpritePhase.Count ||
                !ReferenceEquals(row.Phase, animation.SpritePhase[index]) ||
                duration == (minimum ? row.Minimum : row.Maximum))
                return;

            if (minimum)
                row.Phase!.DurationMin = (uint)duration;
            else
                row.Phase!.DurationMax = (uint)duration;
            RecordDraft();
            if (animationPreviewTimer.IsEnabled && index == (int)SprFramesSlider.Value)
                RestartAnimationPreviewTimer();
        }

        private void SprDefaultPhase_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            GetCurrentAnimation()?.DefaultStartPhase = (uint)(SprDefaultPhase.Value ?? 0);
            RecordDraft();
        }

        private void SprLoopCount_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            GetCurrentAnimation()?.LoopCount = (uint)(SprLoopCount.Value ?? 0);
            RecordDraft();
        }

        private void SprSynchronized_Click(object sender, RoutedEventArgs e)
        {
            var animation = GetCurrentAnimation();
            if (animation == null)
                return;

            bool synchronized = SprSynchronized.IsChecked == true;
            if (IsLegacy)
                animation.AnimationMode = synchronized ? ANIMATION_ANIMATION_MODE.AnimationSynchronized : ANIMATION_ANIMATION_MODE.AnimationAsynchronized;
            else
                animation.Synchronized = synchronized;
            RecordDraft();
        }

        private void SprRandomPhase_Click(object sender, RoutedEventArgs e)
        {
            GetCurrentAnimation()?.RandomStartPhase = SprRandomPhase.IsChecked ?? false;
            RecordDraft();
        }

        private void SprLoopType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var animation = GetCurrentAnimation();
            if (animation == null)
                return;
            if (SprLoopType.SelectedIndex == 0)
                animation.LoopType = ANIMATION_LOOP_TYPE.Pingpong;
            else if (SprLoopType.SelectedIndex == 1)
                animation.LoopType = ANIMATION_LOOP_TYPE.Infinite;
            else if (SprLoopType.SelectedIndex == 2)
                animation.LoopType = ANIMATION_LOOP_TYPE.Counted;
            RecordDraft();
        }

        private void SprApplyForAll_Click(object sender, RoutedEventArgs e)
        {
            var animation = GetCurrentAnimation();
            if (animation == null)
                return;

            var animationSpritePhases = animation.SpritePhase;
            int frame = (int)SprFramesSlider.Value;
            if (frame < 0 || frame >= animationSpritePhases.Count)
                return;
            var minDuration = animationSpritePhases[frame].DurationMin;
            var maxDuration = animationSpritePhases[frame].DurationMax;

            foreach (var spritePhase in animationSpritePhases)
            {
                spritePhase.DurationMin = minDuration;
                spritePhase.DurationMax = maxDuration;
            }

            RecordDraft();
            FrameList.Items.Refresh();
            StatusBar.ShowMessage($"Successfully applied to {animationSpritePhases.Count} frames.");
        }
    }
}
