using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Assets_Editor.Editor.SpriteStudio;

namespace Assets_Editor.Controls.SpriteStudio
{
    public partial class IslandSplitOptionsPanel : UserControl
    {
        public event EventHandler DetectRequested;
        public event EventHandler ExtractRequested;
        public event EventHandler SelectAllRequested;
        public event EventHandler SelectNoneRequested;
        public event EventHandler OptionsChanged;

        public IslandSplitOptionsPanel()
        {
            InitializeComponent();
        }

        public int MinPixelCount => ParseInt(MinPixelsBox?.Text, 16);
        public int MergeGap => Math.Max(0, ParseInt(MergeGapBox?.Text, 0));
        public int IslandPadding => Math.Max(0, ParseInt(PaddingBox?.Text, 0));
        public bool RemoveSource => RemoveSourceCheckBox?.IsChecked == true;

        public OpaqueIslandDetectOptions BuildDetectOptions() => new OpaqueIslandDetectOptions
        {
            AlphaThreshold = 1,
            MinPixelCount = Math.Max(1, MinPixelCount),
            MinWidth = 1,
            MinHeight = 1,
            MergeGap = MergeGap,
            Padding = IslandPadding
        };

        public void SetStatus(string text)
        {
            if (StatusText != null)
                StatusText.Text = text ?? "";
        }

        private void DetectButton_Click(object sender, RoutedEventArgs e) =>
            DetectRequested?.Invoke(this, EventArgs.Empty);

        private void ExtractButton_Click(object sender, RoutedEventArgs e) =>
            ExtractRequested?.Invoke(this, EventArgs.Empty);

        private void SelectAllButton_Click(object sender, RoutedEventArgs e) =>
            SelectAllRequested?.Invoke(this, EventArgs.Empty);

        private void SelectNoneButton_Click(object sender, RoutedEventArgs e) =>
            SelectNoneRequested?.Invoke(this, EventArgs.Empty);

        private void OptionChanged(object sender, RoutedEventArgs e) =>
            OptionsChanged?.Invoke(this, EventArgs.Empty);

        private void OptionBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                OptionsChanged?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
            }
        }

        private static int ParseInt(string text, int fallback) =>
            int.TryParse(text?.Trim(), out int v) ? v : fallback;
    }
}
