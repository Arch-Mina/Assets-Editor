using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;

namespace Assets_Editor;

public partial class OptimizeAssetsWindow : Window
{
    private readonly DatEditor editor;
    private CancellationTokenSource? cancellation;

    public OptimizeAssetsWindow(DatEditor editor)
    {
        InitializeComponent();
        this.editor = editor;
        RemoveProficiencies.Visibility = editor.IsModern ? Visibility.Visible : Visibility.Collapsed;
        RebuildSheets.Visibility = RemoveProficiencies.Visibility;
    }

    private async void Optimize_Click(object sender, RoutedEventArgs e)
    {
        var options = new DatEditor.OptimizationOptions(MergeSprites.IsChecked == true,
            editor.IsModern && RemoveProficiencies.IsChecked == true, RemoveBlank.IsChecked == true,
            RemoveDuplicates.IsChecked == true, IgnoreFlags.IsChecked == true,
            editor.IsModern && RebuildSheets.IsChecked == true);
        if (!options.MergeSprites && !options.RebuildSheets && !options.RemoveProficiencies && !options.RemoveBlank && !options.RemoveDuplicates)
        {
            ProgressText.Text = "Select at least one option.";
            return;
        }

        Options.IsEnabled = OptimizeButton.IsEnabled = false;
        cancellation = new CancellationTokenSource();
        bool done = false;
        try
        {
            ProgressText.Text = "Preparing assets…";
            await editor.OptimizeAssetsAsync(options, new Progress<string>(message => ProgressText.Text = message),
                cancellation.Token);
            done = true;
        }
        catch (OperationCanceledException)
        {
            done = true;
        }
        catch (Exception ex)
        {
            ProgressText.Text = ex.Message;
        }
        finally
        {
            cancellation.Dispose();
            cancellation = null;
            Options.IsEnabled = OptimizeButton.IsEnabled = true;
        }
        if (done)
            Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (cancellation != null)
        {
            cancellation.Cancel();
            e.Cancel = true;
        }
        base.OnClosing(e);
    }
}
