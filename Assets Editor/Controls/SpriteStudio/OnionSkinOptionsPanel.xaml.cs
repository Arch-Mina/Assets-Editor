using System;
using System.Windows;
using System.Windows.Controls;

namespace Assets_Editor.Controls.SpriteStudio
{
    public partial class OnionSkinOptionsPanel : UserControl
    {
        public event EventHandler OptionsChanged;
        public event EventHandler PickModeChanged;
        public event EventHandler ClearManualRequested;

        private bool _suppressPickToggle;

        public OnionSkinOptionsPanel()
        {
            InitializeComponent();
            UpdateOpacityLabel();
        }

        public bool ShowPrevious => ShowPrevCheckBox.IsChecked == true;
        public bool ShowNext => ShowNextCheckBox.IsChecked == true;
        public bool UseTint => TintCheckBox.IsChecked == true;
        public double OpacityPercent => OpacitySlider.Value;

        public bool IsPickingPrev
        {
            get => PickPrevToggle.IsChecked == true;
            set
            {
                if (PickPrevToggle.IsChecked == value)
                    return;
                _suppressPickToggle = true;
                PickPrevToggle.IsChecked = value;
                _suppressPickToggle = false;
            }
        }

        public bool IsPickingNext
        {
            get => PickNextToggle.IsChecked == true;
            set
            {
                if (PickNextToggle.IsChecked == value)
                    return;
                _suppressPickToggle = true;
                PickNextToggle.IsChecked = value;
                _suppressPickToggle = false;
            }
        }

        public void SetAssignmentStatus(string text, bool hasManual)
        {
            AssignmentStatusText.Text = text;
            AssignmentStatusText.SetResourceReference(TextBlock.ForegroundProperty, hasManual ? "EditorSuccess" : "MaterialDesignBodyLight");
            ClearManualButton.IsEnabled = hasManual;
        }

        private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            UpdateOpacityLabel();
            OptionsChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OptionChanged(object sender, RoutedEventArgs e) =>
            OptionsChanged?.Invoke(this, EventArgs.Empty);

        private void PickPrevToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressPickToggle)
                return;
            if (PickPrevToggle.IsChecked == true)
            {
                _suppressPickToggle = true;
                PickNextToggle.IsChecked = false;
                _suppressPickToggle = false;
            }
            PickModeChanged?.Invoke(this, EventArgs.Empty);
        }

        private void PickNextToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressPickToggle)
                return;
            if (PickNextToggle.IsChecked == true)
            {
                _suppressPickToggle = true;
                PickPrevToggle.IsChecked = false;
                _suppressPickToggle = false;
            }
            PickModeChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ClearManualButton_Click(object sender, RoutedEventArgs e) =>
            ClearManualRequested?.Invoke(this, EventArgs.Empty);

        private void UpdateOpacityLabel()
        {
            if (OpacityValueText != null)
                OpacityValueText.Text = $"{(int)OpacitySlider.Value}%";
        }
    }
}
