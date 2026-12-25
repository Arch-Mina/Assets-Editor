using System;
using System.Windows;
using System.Windows.Controls;
using Assets_Editor.Editor.SpriteStudio;

namespace Assets_Editor.Controls.SpriteStudio
{
    public partial class AlignContentOptionsPanel : UserControl
    {
        public event EventHandler ApplyRequested;
        public event EventHandler PickPivotChanged;
        public event EventHandler ClearPivotRequested;

        public AlignContentOptionsPanel()
        {
            InitializeComponent();
        }

        public ContentAlignHorizontal Horizontal =>
            HLeftRadio.IsChecked == true ? ContentAlignHorizontal.Left
            : HCenterRadio.IsChecked == true ? ContentAlignHorizontal.Center
            : ContentAlignHorizontal.Right;

        public ContentAlignVertical Vertical =>
            VTopRadio.IsChecked == true ? ContentAlignVertical.Top
            : VBottomRadio.IsChecked == true ? ContentAlignVertical.Bottom
            : ContentAlignVertical.Middle;

        public bool MatchFirst => MatchFirstCheckBox.IsChecked == true;

        public bool IsPickingPivot
        {
            get => PickPivotToggle.IsChecked == true;
            set
            {
                if (PickPivotToggle.IsChecked != value)
                    PickPivotToggle.IsChecked = value;
            }
        }

        public void SetPivotStatus(string text, bool hasPivot)
        {
            PivotStatusText.Text = text;
            PivotStatusText.Foreground = hasPivot
                ? System.Windows.Media.Brushes.DarkGreen
                : System.Windows.Media.Brushes.Gray;
            ClearPivotButton.IsEnabled = hasPivot;

            bool useAuto = !hasPivot;
            HorizontalGroup.IsEnabled = useAuto;
            VerticalGroup.IsEnabled = useAuto;
            MatchFirstCheckBox.IsEnabled = useAuto;
        }

        private void ApplyButton_Click(object sender, RoutedEventArgs e) =>
            ApplyRequested?.Invoke(this, EventArgs.Empty);

        private void PickPivotToggle_Changed(object sender, RoutedEventArgs e) =>
            PickPivotChanged?.Invoke(this, EventArgs.Empty);

        private void ClearPivotButton_Click(object sender, RoutedEventArgs e) =>
            ClearPivotRequested?.Invoke(this, EventArgs.Empty);
    }
}
