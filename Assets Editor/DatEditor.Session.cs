using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Xceed.Wpf.Toolkit;
using MessageBox = System.Windows.MessageBox;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        private bool returnToStart;
        private int projectRevision;
        private int compiledRevision;
        private bool hasPropertyChanges;

        internal void MarkProjectChanged() => projectRevision++;

        private void TrackPropertyChanges()
        {
            PropertiesTab.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(PropertyChanged));
            PropertiesTab.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(PropertyChanged));
            PropertiesTab.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(PropertyChanged));
            PropertiesTab.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(PropertyChanged));
            PropertiesTab.AddHandler(IntegerUpDown.ValueChangedEvent, new RoutedPropertyChangedEventHandler<object>(PropertyChanged));
            A_FlagNPCData.CellEditEnding += (_, e) =>
            {
                if (isObjectLoaded && e.EditAction == DataGridEditAction.Commit)
                    hasPropertyChanges = true;
            };
        }

        private void PropertyChanged(object sender, RoutedEventArgs e)
        {
            if (isObjectLoaded && e.OriginalSource is CheckBox or ComboBox or IntegerUpDown or TextBox)
                hasPropertyChanges = true;
        }

        private bool HasUnsavedChanges()
        {
            if (projectRevision != compiledRevision || OwnedWindows.OfType<SprEditor>().Any(window => window.HasUnsavedSheet))
                return true;

            if (!isObjectLoaded || ObjListView.SelectedItem is not ShowList item)
                return false;

            return hasPropertyChanges || !CurrentObjectAppearance.Equals(FindAppearance(item.Id));
        }

        private void CloseEditor_Click(object sender, RoutedEventArgs e)
        {
            returnToStart = true;
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!LegacyCompileBox.IsEnabled || !CompileBox.IsEnabled || !CompileToImagesBox.IsEnabled)
            {
                e.Cancel = true;
            }
            else if (!e.Cancel && HasUnsavedChanges())
            {
                e.Cancel = MessageBox.Show(this, "There are unsaved changes. Close the editor and discard them?",
                    "Unsaved changes", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                    != MessageBoxResult.Yes;
            }

            if (e.Cancel)
                returnToStart = false;
            else
                SavePaneLayout();
        }

        private void NewWindow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Application path is unavailable.");
                var start = new ProcessStartInfo(executable)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Environment.CurrentDirectory
                };
                if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                    start.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);

                using var process = Process.Start(start);
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
            {
                ErrorManager.ShowError($"Could not open a new window. {exception.Message}");
            }
        }
    }
}
