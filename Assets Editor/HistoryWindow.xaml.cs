using System;
using System.Linq;
using System.Windows;

namespace Assets_Editor;

public partial class HistoryWindow : Window
{
    private readonly EditHistory history;
    private readonly Action applyLimit;

    internal HistoryWindow(EditHistory history, Action applyLimit)
    {
        InitializeComponent();
        this.history = history;
        this.applyLimit = applyLimit;
        Limit.Value = MainWindow.SettingsList.HistoryLimit;
        history.Changed += Refresh;
        Closed += (_, _) => history.Changed -= Refresh;
        Refresh();
    }

    private void Refresh()
    {
        Steps.ItemsSource = history.Entries.ToArray();
        UndoButton.IsEnabled = history.UndoName != null;
        RedoButton.IsEnabled = history.RedoName != null;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (Limit.Value is not int limit)
            return;
        MainWindow.SettingsList.HistoryLimit = limit;
        MainWindow.SaveEditorSettings();
        applyLimit();
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => history.Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => history.Redo();
}
