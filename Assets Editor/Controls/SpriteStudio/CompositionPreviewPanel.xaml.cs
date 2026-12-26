using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Assets_Editor.Editor.SpriteStudio;

namespace Assets_Editor.Controls.SpriteStudio
{
    public partial class CompositionPreviewPanel : UserControl
    {
        public event EventHandler OptionsChanged;
        public event EventHandler PickModeChanged;
        public event EventHandler ClearPicksRequested;

        private bool _suppressPickToggle;

        public CompositionPreviewPanel()
        {
            InitializeComponent();
            UpdateOpacityLabels();
            ApplyZoomFromCombo();
        }

        public bool IsPickingA
        {
            get => PickAToggle.IsChecked == true;
            set
            {
                if (PickAToggle.IsChecked == value)
                    return;
                _suppressPickToggle = true;
                PickAToggle.IsChecked = value;
                _suppressPickToggle = false;
            }
        }

        public bool IsPickingB
        {
            get => PickBToggle.IsChecked == true;
            set
            {
                if (PickBToggle.IsChecked == value)
                    return;
                _suppressPickToggle = true;
                PickBToggle.IsChecked = value;
                _suppressPickToggle = false;
            }
        }

        public bool FollowFocusA => FollowACheckBox.IsChecked == true;
        public bool FollowFocusB => FollowBCheckBox.IsChecked == true;
        public bool FlipA => FlipACheckBox.IsChecked == true;
        public bool FlipB => FlipBCheckBox.IsChecked == true;

        public double OpacityA => OpacityASlider.Value / 100.0;
        public double OpacityB => OpacityBSlider.Value / 100.0;
        public double ZoomFactor => PreviewZoomTransform?.ScaleX ?? 4.0;

        public CompositionLayoutMode LayoutMode
        {
            get
            {
                if (LayoutCombo?.SelectedItem is ComboBoxItem item && item.Tag is string tag)
                {
                    return tag == "SideBySide"
                        ? CompositionLayoutMode.SideBySide
                        : CompositionLayoutMode.Overlap;
                }
                return CompositionLayoutMode.SideBySide;
            }
        }

        public CompositionBlendMode BlendMode
        {
            get
            {
                if (BlendCombo?.SelectedItem is ComboBoxItem item && item.Tag is string tag)
                {
                    return tag switch
                    {
                        "Additive" => CompositionBlendMode.Additive,
                        "Difference" => CompositionBlendMode.Difference,
                        _ => CompositionBlendMode.Normal
                    };
                }
                return CompositionBlendMode.Normal;
            }
        }

        public void SetSlotALabel(string text) => SlotALabel.Text = $"A: {text}";
        public void SetSlotBLabel(string text) => SlotBLabel.Text = $"B: {text}";

        public void SetFollowFocusA(bool value)
        {
            if (FollowACheckBox.IsChecked == value)
                return;
            FollowACheckBox.IsChecked = value;
        }

        public void SetFollowFocusB(bool value)
        {
            if (FollowBCheckBox.IsChecked == value)
                return;
            FollowBCheckBox.IsChecked = value;
        }

        public void SetPreview(ImageSource source)
        {
            PreviewImage.Source = source;
        }

        public void ClearPickToggles()
        {
            _suppressPickToggle = true;
            PickAToggle.IsChecked = false;
            PickBToggle.IsChecked = false;
            _suppressPickToggle = false;
        }

        private void PickToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressPickToggle)
                return;

            if (sender == PickAToggle && PickAToggle.IsChecked == true)
            {
                _suppressPickToggle = true;
                PickBToggle.IsChecked = false;
                _suppressPickToggle = false;
            }
            else if (sender == PickBToggle && PickBToggle.IsChecked == true)
            {
                _suppressPickToggle = true;
                PickAToggle.IsChecked = false;
                _suppressPickToggle = false;
            }

            PickModeChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e) =>
            ClearPicksRequested?.Invoke(this, EventArgs.Empty);

        private void OptionChanged(object sender, RoutedEventArgs e) =>
            OptionsChanged?.Invoke(this, EventArgs.Empty);

        private void BlendCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;
            OptionsChanged?.Invoke(this, EventArgs.Empty);
        }

        private void LayoutCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;
            OptionsChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ZoomCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyZoomFromCombo();
        }

        private void ApplyZoomFromCombo()
        {
            double z = 4.0;
            if (ZoomCombo?.SelectedItem is ComboBoxItem item &&
                item.Tag is string tag &&
                double.TryParse(tag, out double parsed) &&
                parsed > 0)
            {
                z = parsed;
            }

            if (PreviewZoomTransform != null)
            {
                PreviewZoomTransform.ScaleX = z;
                PreviewZoomTransform.ScaleY = z;
            }
        }

        private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            UpdateOpacityLabels();
            if (!IsLoaded)
                return;
            OptionsChanged?.Invoke(this, EventArgs.Empty);
        }

        private void UpdateOpacityLabels()
        {
            if (OpacityAText != null)
                OpacityAText.Text = $"{(int)OpacityASlider.Value}%";
            if (OpacityBText != null)
                OpacityBText.Text = $"{(int)OpacityBSlider.Value}%";
        }
    }
}
