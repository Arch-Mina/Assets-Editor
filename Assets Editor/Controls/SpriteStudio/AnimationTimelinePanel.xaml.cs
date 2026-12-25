using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MaterialDesignThemes.Wpf;

namespace Assets_Editor.Controls.SpriteStudio
{
    public sealed class TimelineFrameVm : INotifyPropertyChanged
    {
        private ImageSource _thumbnail;
        private string _label;
        private string _indexLabel;
        private bool _isInPlayback = true;

        public System.Windows.Controls.Image Sprite { get; set; }

        public ImageSource Thumbnail
        {
            get => _thumbnail;
            set { if (_thumbnail != value) { _thumbnail = value; OnPropertyChanged(); } }
        }

        public string Label
        {
            get => _label;
            set { if (_label != value) { _label = value; OnPropertyChanged(); } }
        }

        public string IndexLabel
        {
            get => _indexLabel;
            set { if (_indexLabel != value) { _indexLabel = value; OnPropertyChanged(); } }
        }

        /// <summary>When true, this frame is included in Play / Prev / Next.</summary>
        public bool IsInPlayback
        {
            get => _isInPlayback;
            set { if (_isInPlayback != value) { _isInPlayback = value; OnPropertyChanged(); } }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public partial class AnimationTimelinePanel : UserControl
    {
        public event EventHandler AddSelectedRequested;
        public event EventHandler PickModeChanged;
        public event EventHandler RemoveRequested;
        public event EventHandler ClearRequested;
        public event EventHandler PlayPauseRequested;
        public event EventHandler StopRequested;
        public event EventHandler PrevRequested;
        public event EventHandler NextRequested;
        public event EventHandler PlayheadChanged;
        public event EventHandler FramesReordered;

        private bool _suppressSelection;
        private bool _suppressPickToggle;
        private Point _dragStart;
        private TimelineFrameVm _dragItem;
        private bool _dragging;

        public ObservableCollection<TimelineFrameVm> Frames { get; } = new ObservableCollection<TimelineFrameVm>();

        public AnimationTimelinePanel()
        {
            InitializeComponent();
            ApplyZoomFromCombo();
        }

        public bool IsPicking
        {
            get => PickToggle.IsChecked == true;
            set
            {
                if (PickToggle.IsChecked == value)
                    return;
                _suppressPickToggle = true;
                PickToggle.IsChecked = value;
                _suppressPickToggle = false;
            }
        }

        public bool ReplaceOnAdd => ReplaceCheckBox.IsChecked == true;
        public bool Loop => LoopCheckBox.IsChecked == true;
        public double Speed => SpeedSlider?.Value > 0 ? SpeedSlider.Value : 1.0;

        /// <summary>
        /// Indices included in playback. If none are checked, all frames play.
        /// </summary>
        public List<int> GetPlaybackIndices()
        {
            var selected = new List<int>();
            for (int i = 0; i < Frames.Count; i++)
            {
                if (Frames[i].IsInPlayback)
                    selected.Add(i);
            }
            if (selected.Count == 0)
            {
                for (int i = 0; i < Frames.Count; i++)
                    selected.Add(i);
            }
            return selected;
        }

        public int FindNextPlaybackIndex(int currentIndex, int direction)
        {
            var indices = GetPlaybackIndices();
            if (indices.Count == 0)
                return -1;

            if (direction == 0)
                return indices.Contains(currentIndex) ? currentIndex : indices[0];

            if (currentIndex < 0)
                return direction > 0 ? indices[0] : indices[indices.Count - 1];

            int pos = indices.IndexOf(currentIndex);
            if (pos < 0)
            {
                // Jump to nearest in the step direction
                if (direction > 0)
                {
                    foreach (int idx in indices)
                    {
                        if (idx > currentIndex)
                            return idx;
                    }
                    return Loop ? indices[0] : indices[indices.Count - 1];
                }
                for (int i = indices.Count - 1; i >= 0; i--)
                {
                    if (indices[i] < currentIndex)
                        return indices[i];
                }
                return Loop ? indices[indices.Count - 1] : indices[0];
            }

            int nextPos = pos + direction;
            if (nextPos >= indices.Count)
                return Loop ? indices[0] : -1; // -1 = end of non-loop play
            if (nextPos < 0)
                return Loop ? indices[indices.Count - 1] : -1;
            return indices[nextPos];
        }

        public int PlayheadIndex
        {
            get => FrameList?.SelectedIndex ?? -1;
            set
            {
                if (FrameList == null)
                    return;
                _suppressSelection = true;
                if (value >= 0 && value < Frames.Count)
                    FrameList.SelectedIndex = value;
                else
                    FrameList.SelectedIndex = -1;
                _suppressSelection = false;
                UpdateFrameCounter();
            }
        }

        public void SetPlaying(bool playing)
        {
            if (PlayPauseIcon != null)
                PlayPauseIcon.Kind = playing ? PackIconKind.Pause : PackIconKind.Play;
        }

        public void SetPreview(ImageSource source)
        {
            if (PreviewImage != null)
                PreviewImage.Source = source;
        }

        public void UpdateFrameCounter()
        {
            if (FrameCounterText == null)
                return;
            int n = Frames.Count;
            int i = PlayheadIndex;
            if (n == 0)
                FrameCounterText.Text = "0 / 0";
            else if (i < 0)
                FrameCounterText.Text = $"— / {n}";
            else
                FrameCounterText.Text = $"{i + 1} / {n}";
        }

        public void RefreshIndexLabels()
        {
            for (int i = 0; i < Frames.Count; i++)
                Frames[i].IndexLabel = $"{i + 1}";
            UpdateFrameCounter();
        }

        public void ClearPickToggle()
        {
            _suppressPickToggle = true;
            PickToggle.IsChecked = false;
            _suppressPickToggle = false;
        }

        private void AddSelectedButton_Click(object sender, RoutedEventArgs e) =>
            AddSelectedRequested?.Invoke(this, EventArgs.Empty);

        private void RemoveButton_Click(object sender, RoutedEventArgs e) =>
            RemoveRequested?.Invoke(this, EventArgs.Empty);

        private void ClearButton_Click(object sender, RoutedEventArgs e) =>
            ClearRequested?.Invoke(this, EventArgs.Empty);

        private void PlayPauseButton_Click(object sender, RoutedEventArgs e) =>
            PlayPauseRequested?.Invoke(this, EventArgs.Empty);

        private void StopButton_Click(object sender, RoutedEventArgs e) =>
            StopRequested?.Invoke(this, EventArgs.Empty);

        private void PrevButton_Click(object sender, RoutedEventArgs e) =>
            PrevRequested?.Invoke(this, EventArgs.Empty);

        private void NextButton_Click(object sender, RoutedEventArgs e) =>
            NextRequested?.Invoke(this, EventArgs.Empty);

        private void PickToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressPickToggle)
                return;
            PickModeChanged?.Invoke(this, EventArgs.Empty);
        }

        private void FrameList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateFrameCounter();
            if (_suppressSelection)
                return;
            PlayheadChanged?.Invoke(this, EventArgs.Empty);
        }

        private void MoveLeftButton_Click(object sender, RoutedEventArgs e)
        {
            int i = PlayheadIndex;
            if (i <= 0 || i >= Frames.Count)
                return;
            Frames.Move(i, i - 1);
            RefreshIndexLabels();
            PlayheadIndex = i - 1;
            FramesReordered?.Invoke(this, EventArgs.Empty);
        }

        private void MoveRightButton_Click(object sender, RoutedEventArgs e)
        {
            int i = PlayheadIndex;
            if (i < 0 || i >= Frames.Count - 1)
                return;
            Frames.Move(i, i + 1);
            RefreshIndexLabels();
            PlayheadIndex = i + 1;
            FramesReordered?.Invoke(this, EventArgs.Empty);
        }

        private void PlaySelectAllButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var frame in Frames)
                frame.IsInPlayback = true;
        }

        private void PlaySelectNoneButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var frame in Frames)
                frame.IsInPlayback = false;
        }

        private void PlaybackCheckBox_Click(object sender, RoutedEventArgs e)
        {
            // Keep click from changing ListBox playhead selection
            e.Handled = true;
        }

        private void ZoomCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            ApplyZoomFromCombo();

        private void ApplyZoomFromCombo()
        {
            if (PreviewImage == null || PreviewZoomTransform == null)
                return;

            bool fit = ZoomCombo?.SelectedItem is ComboBoxItem fitItem &&
                       fitItem.Tag is string fitTag &&
                       string.Equals(fitTag, "Fit", StringComparison.OrdinalIgnoreCase);

            if (fit)
            {
                PreviewImage.Stretch = Stretch.Uniform;
                PreviewZoomTransform.ScaleX = 1;
                PreviewZoomTransform.ScaleY = 1;
                // Bind image to viewport so Uniform can see available size
                PreviewImage.Width = double.NaN;
                PreviewImage.Height = double.NaN;
                if (PreviewFrame != null)
                {
                    PreviewImage.MaxWidth = Math.Max(32, PreviewFrame.ActualWidth - 4);
                    PreviewImage.MaxHeight = Math.Max(32, PreviewFrame.ActualHeight - 4);
                }
                return;
            }

            double z = 2.0;
            if (ZoomCombo?.SelectedItem is ComboBoxItem item &&
                item.Tag is string tag &&
                double.TryParse(tag, out double parsed) &&
                parsed > 0)
            {
                z = parsed;
            }

            PreviewImage.Stretch = Stretch.None;
            PreviewImage.MaxWidth = double.PositiveInfinity;
            PreviewImage.MaxHeight = double.PositiveInfinity;
            PreviewImage.Width = double.NaN;
            PreviewImage.Height = double.NaN;
            PreviewZoomTransform.ScaleX = z;
            PreviewZoomTransform.ScaleY = z;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            // Keep Fit mode filling the larger preview pane when the dock resizes
            if (ZoomCombo?.SelectedItem is ComboBoxItem item &&
                item.Tag is string tag &&
                string.Equals(tag, "Fit", StringComparison.OrdinalIgnoreCase))
            {
                ApplyZoomFromCombo();
            }
        }

        private void FrameCell_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStart = e.GetPosition(null);
            _dragItem = (sender as FrameworkElement)?.DataContext as TimelineFrameVm;
            _dragging = false;
        }

        private void FrameList_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _dragItem == null)
                return;

            var pos = e.GetPosition(null);
            if (!_dragging &&
                (Math.Abs(pos.X - _dragStart.X) > SystemParameters.MinimumHorizontalDragDistance ||
                 Math.Abs(pos.Y - _dragStart.Y) > SystemParameters.MinimumVerticalDragDistance))
            {
                _dragging = true;
                DragDrop.DoDragDrop(FrameList, _dragItem, DragDropEffects.Move);
                _dragItem = null;
                _dragging = false;
            }
        }

        private void FrameList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _dragItem = null;
            _dragging = false;
        }

        private void FrameList_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(TimelineFrameVm)))
                e.Effects = DragDropEffects.Move;
            else
                e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private void FrameList_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(typeof(TimelineFrameVm)) is not TimelineFrameVm dragged)
                return;

            int from = Frames.IndexOf(dragged);
            if (from < 0)
                return;

            var pos = e.GetPosition(FrameList);
            int to = GetDropIndex(pos);
            if (to < 0)
                to = Frames.Count - 1;
            if (to > from)
                to--;
            to = Math.Clamp(to, 0, Frames.Count - 1);
            if (to == from)
                return;

            Frames.Move(from, to);
            RefreshIndexLabels();
            PlayheadIndex = to;
            FramesReordered?.Invoke(this, EventArgs.Empty);
        }

        private int GetDropIndex(Point pos)
        {
            for (int i = 0; i < Frames.Count; i++)
            {
                if (FrameList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container)
                    continue;
                var bounds = container.TransformToAncestor(FrameList).TransformBounds(
                    new Rect(0, 0, container.ActualWidth, container.ActualHeight));
                if (pos.X < bounds.Right)
                    return i;
            }
            return Frames.Count;
        }
    }
}
