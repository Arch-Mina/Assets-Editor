using Microsoft.Win32;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;

namespace Assets_Editor
{
    public partial class MainWindow
    {
        private bool creating;

        private void Structure_SelectionChanged(object sender, RoutedEventArgs e)
        {
            if (Structure.SelectedItem is not VersionInfo version)
                return;

            bool extendedAlwaysEnabled = version.Structure >= 5;
            bool enhancedFeaturesAlwaysEnabled = version.Structure >= 6;
            Extended.IsChecked = extendedAlwaysEnabled || Extended.IsChecked == true;
            FrameDurations.IsChecked = enhancedFeaturesAlwaysEnabled || FrameDurations.IsChecked == true;
            FrameGroups.IsChecked = enhancedFeaturesAlwaysEnabled || FrameGroups.IsChecked == true;

            Extended.IsEnabled = !extendedAlwaysEnabled;
            FrameDurations.IsEnabled = !enhancedFeaturesAlwaysEnabled;
            FrameGroups.IsEnabled = !enhancedFeaturesAlwaysEnabled;
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "Select an empty project folder" };
            if (dialog.ShowDialog(this) == true)
                ProjectPath.Text = dialog.FolderName;
        }

        private static bool TryParseSignature(string text, out uint signature)
        {
            string hex = text.Trim();
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                hex = hex[2..];
            return uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out signature);
        }

        private async void Create_Click(object sender, RoutedEventArgs e)
        {
            if (creating || worker.IsBusy)
                return;

            bool legacy = LegacyFormat.IsChecked == true;
            uint datSignature = 0;
            uint sprSignature = 0;
            if (legacy && (!TryParseSignature(DatSignatureInput.Text, out datSignature) ||
                           !TryParseSignature(SprSignatureInput.Text, out sprSignature)))
            {
                ErrorText.Text = "Enter both signatures as hexadecimal numbers with up to 8 digits.";
                return;
            }

            if (legacy && Structure.SelectedItem is not VersionInfo)
            {
                ErrorText.Text = "Select a DAT structure.";
                return;
            }

            string path = ProjectPath.Text.Trim();
            if (!Path.IsPathFullyQualified(path))
            {
                ErrorText.Text = "Select an empty folder or enter a full path for a new one.";
                return;
            }

            var preset = new PresetSettings
            {
                ClientPath = path,
                Version = (Structure.SelectedItem as VersionInfo)?.Structure ?? 0,
                Extended = !legacy || Extended.IsChecked == true,
                Transparent = !legacy || Transparency.IsChecked == true,
                FrameGroups = !legacy || FrameGroups.IsChecked == true,
                FrameDurations = !legacy || FrameDurations.IsChecked == true
            };

            ErrorText.Text = "";
            creating = true;
            IsEnabled = false;
            try
            {
                await ProjectFiles.CreateAsync(preset, legacy, datSignature, sprSignature);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                ErrorText.Text = ex.Message;
                return;
            }
            finally
            {
                creating = false;
                IsEnabled = true;
            }
            string folderName = new DirectoryInfo(preset.ClientPath).Name;
            preset.Name = folderName;
            for (int suffix = 2; SettingsList.Presets.Any(p => string.Equals(p.Name, preset.Name, StringComparison.OrdinalIgnoreCase)); suffix++)
                preset.Name = $"{folderName} ({suffix})";

            SettingsList.Presets.Add(preset);
            CurrentPresetDropdown.ItemsSource = SettingsList.Presets;
            CurrentPresetDropdown.SelectedItem = preset;
            SaveEditorSettings();
            if (ReferenceEquals(currentPreset, preset) && LoadAssets.IsEnabled)
            {
                ProjectPath.Clear();
                LoadAssets_Click(sender, e);
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (creating)
                e.Cancel = true;
        }
    }
}
