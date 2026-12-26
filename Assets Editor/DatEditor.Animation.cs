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
            if (IsOutfitsMenuOpened() && CurrentGroupIndex > 0)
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

        private void SprPhaseMin_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (updatingPhaseControls)
                return;
            var animation = GetCurrentAnimation();
            int frame = (int)SprFramesSlider.Value;
            if (animation != null && frame >= 0 && frame < animation.SpritePhase.Count)
                animation.SpritePhase[frame].DurationMin = (uint)(SprPhaseMin.Value ?? 100);
            RecordDraft();
        }

        private void SprPhaseMax_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (updatingPhaseControls)
                return;
            var animation = GetCurrentAnimation();
            int frame = (int)SprFramesSlider.Value;
            if (animation != null && frame >= 0 && frame < animation.SpritePhase.Count)
                animation.SpritePhase[frame].DurationMax = (uint)(SprPhaseMax.Value ?? 100);
            RecordDraft();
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

            var minDuration = (uint)(SprPhaseMin.Value ?? 100);
            var maxDuration = (uint)(SprPhaseMax.Value ?? 100);
            var animationSpritePhases = animation.SpritePhase;

            foreach (var spritePhase in animationSpritePhases)
            {
                spritePhase.DurationMin = minDuration;
                spritePhase.DurationMax = maxDuration;
            }

            RecordDraft();
            StatusBar.ShowMessage($"Successfully applied to {animationSpritePhases.Count} frames.");
        }
    }
}
