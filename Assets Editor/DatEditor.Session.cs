using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        private bool returnToStart;
        private bool compilingOnClose;
        private int projectRevision;
        private int compiledRevision;
        private bool hasPropertyChanges;

        private bool HasUnsavedChanges()
        {
            if (projectRevision != compiledRevision || soundSummary?.Dirty == true ||
                OwnedWindows.OfType<SprEditor>().Any(window => window.HasUnsavedSheet) ||
                OwnedWindows.OfType<SpriteStudioWindow>().Any(window => window.HasUnsavedWork))
                return true;

            return isObjectLoaded && hasPropertyChanges;
        }

        private void CloseEditor_Click(object sender, RoutedEventArgs e)
        {
            returnToStart = true;
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (compilingOnClose || projectEdit != null || !LegacyCompileBox.IsEnabled || !CompileBox.IsEnabled || !CompileToImagesBox.IsEnabled)
            {
                e.Cancel = true;
            }
            else if (!e.Cancel && proficiencyWindow?.Content is ProficiencyView view && !view.ConfirmClose())
            {
                e.Cancel = true;
            }
            else if (!e.Cancel && HasUnsavedChanges())
            {
                var choice = ConfirmClose();
                e.Cancel = choice != MessageBoxResult.No;
                if (choice == MessageBoxResult.Yes)
                {
                    CompileOnClose();
                    return;
                }
            }

            if (e.Cancel)
                returnToStart = false;
            else
                SavePaneLayout();
        }

        private MessageBoxResult ConfirmClose()
        {
            var dialog = new Window
            {
                Owner = this,
                Title = "Unsaved changes",
                Style = (Style)FindResource("MaterialDesignWindow"),
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false
            };
            var content = new StackPanel { Margin = new Thickness(20) };
            content.Children.Add(new TextBlock { Text = "Do you want to save changes?", Margin = new Thickness(0, 0, 0, 20) });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var choice = MessageBoxResult.Cancel;
            void AddButton(string label, MessageBoxResult result)
            {
                var button = new Button
                {
                    Content = label,
                    Margin = new Thickness(buttons.Children.Count == 0 ? 0 : 8, 0, 0, 0),
                    IsCancel = result == MessageBoxResult.Cancel
                };
                button.Click += (_, _) =>
                {
                    choice = result;
                    dialog.Close();
                };
                buttons.Children.Add(button);
            }
            AddButton("Save", MessageBoxResult.Yes);
            AddButton("Exit without saving", MessageBoxResult.No);
            AddButton("Cancel", MessageBoxResult.Cancel);
            content.Children.Add(buttons);
            dialog.Content = content;
            dialog.ShowDialog();
            return choice;
        }

        private async void CompileOnClose()
        {
            compilingOnClose = true;
            bool saved = false;
            try
            {
                // Leave the original Closing event before requesting a second close.
                await System.Windows.Threading.Dispatcher.Yield();
                foreach (var sheet in OwnedWindows.OfType<SprEditor>().Where(window => window.HasUnsavedSheet).ToArray())
                {
                    if (!sheet.StageCurrentSheet())
                        return;
                }
                if (!ImportUnsavedStudioWork())
                    return;
                if (isObjectLoaded && hasPropertyChanges)
                {
                    if (!SaveCurrentObject())
                        return;
                }
                if (IsLegacy)
                {
                    OpenLegacyCompileDialog();
                    saved = await CompileLegacyClient(MainWindow._datPath, MainWindow._sprPath);
                }
                else
                    saved = CompileModern();
            }
            catch (Exception ex)
            {
                MainWindow.Log(ex.ToString(), "Error");
                ErrorManager.ShowError(ex.Message);
            }
            finally
            {
                compilingOnClose = false;
                if (!saved)
                    returnToStart = false;
            }
            if (saved && !HasUnsavedChanges())
                Close();
            else
                returnToStart = false;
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
