using System;
using System.Windows;
using System.Windows.Controls;

namespace Assets_Editor.Controls.SpriteStudio
{
    public partial class MagicWandOptionsPanel : UserControl
    {
        private bool _suppressPresetSync;

        public event EventHandler SelectAllOpaqueRequested;

        public MagicWandOptionsPanel()
        {
            InitializeComponent();
            UpdateToleranceLabel();
        }

        public int Tolerance => (int)ToleranceSlider.Value;

        public bool ContiguousOnly => ContiguousCheckBox.IsChecked == true;

        public bool SampleAlpha => SampleAlphaCheckBox.IsChecked == true;

        private void ToleranceSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            UpdateToleranceLabel();
            if (_suppressPresetSync)
                return;

            int value = (int)ToleranceSlider.Value;
            _suppressPresetSync = true;
            foreach (ComboBoxItem item in TolerancePresetCombo.Items)
            {
                if (item.Tag is string tag && int.TryParse(tag, out int preset) && preset == value)
                {
                    TolerancePresetCombo.SelectedItem = item;
                    _suppressPresetSync = false;
                    return;
                }
            }
            TolerancePresetCombo.SelectedIndex = -1;
            _suppressPresetSync = false;
        }

        private void TolerancePresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressPresetSync || TolerancePresetCombo.SelectedItem is not ComboBoxItem item)
                return;
            if (item.Tag is not string tag || !int.TryParse(tag, out int preset))
                return;

            _suppressPresetSync = true;
            ToleranceSlider.Value = preset;
            _suppressPresetSync = false;
            UpdateToleranceLabel();
        }

        private void SelectAllOpaqueButton_Click(object sender, RoutedEventArgs e) =>
            SelectAllOpaqueRequested?.Invoke(this, EventArgs.Empty);

        private void UpdateToleranceLabel()
        {
            if (ToleranceValueText != null)
                ToleranceValueText.Text = ((int)ToleranceSlider.Value).ToString();
        }
    }
}
