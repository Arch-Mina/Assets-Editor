using System;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using Newtonsoft.Json.Linq;
using Catalog = Assets_Editor.MainWindow.Catalog;

namespace Assets_Editor;

public partial class DatEditor
{
    internal event Action ProficienciesChanged
    {
        add => history.Changed += value;
        remove => history.Changed -= value;
    }

    private void SelectProficiency_Click(object sender, RoutedEventArgs e)
    {
        if (!IsModern)
            return;

        var picker = new ProficiencyView(this, true);
        var dialog = new Window
        {
            Owner = Window.GetWindow(A_FlagProficiencyId),
            Title = "Select proficiency",
            Content = picker,
            Width = 1080,
            Height = 580,
            MinWidth = 680,
            MinHeight = 350,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Style = (Style)FindResource("MaterialDesignWindow")
        };
        picker.SelectId(A_FlagProficiency.IsChecked == true ? A_FlagProficiencyId.Value : null);
        bool selected = dialog.ShowDialog() == true;
        if (picker.EditRequested && picker.SelectedId is int editId)
            OpenProficiency(editId);
        else if (selected && picker.SelectedId is int id)
        {
            A_FlagProficiency.IsChecked = true;
            A_FlagProficiencyId.Value = id;
        }
    }

    private Window? proficiencyWindow;

    private void ProficiencyMenu_Click(object sender, RoutedEventArgs e) => OpenProficiency(null);

    private void OpenProficiency(int? id)
    {
        if (!IsModern)
            return;
        if (proficiencyWindow == null)
        {
            var view = new ProficiencyView(this, false);
            var window = new Window
            {
                Owner = this, Title = "Proficiency Editor", Content = view,
                Style = (Style)FindResource("MaterialDesignWindow"),
                Width = 1120, Height = 650, MinWidth = 720, MinHeight = 400,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false
            };
            window.SetBinding(IsEnabledProperty, new Binding(nameof(IsHitTestVisible)) { Source = MainContent });
            window.Closing += (_, e) => e.Cancel = !view.ConfirmClose();
            window.Closed += (_, _) => proficiencyWindow = null;
            proficiencyWindow = window;
            window.Show();
        }
        if (id.HasValue)
            ((ProficiencyView)proficiencyWindow.Content).SelectId(id);
        if (proficiencyWindow.WindowState == WindowState.Minimized)
            proficiencyWindow.WindowState = WindowState.Normal;
        proficiencyWindow.Activate();
    }

    internal void OpenProficiencyItem(uint id)
    {
        if (ObjectMenu.SelectedIndex == 1 && loadedAppearance?.Id == id)
        {
            (Window.GetWindow(PropertiesPane) ?? this).Activate();
            return;
        }
        if (hasPropertyChanges)
        {
            StatusBar.ShowMessage("Save the current object before opening another item.");
            return;
        }

        foreach (var pane in panes.Where(p => p.View == ObjectsPane || p.View == PropertiesPane))
            if (pane.Layout.Hidden)
                SetPaneVisible(pane, true);
        ObjectMenu.SelectedIndex = 1;
        UpdateShowList(1, id);
        (Window.GetWindow(PropertiesPane) ?? this).Activate();
    }

    internal static JArray LoadProficiencies()
    {
        var entry = MainWindow.catalog.SingleOrDefault(c => c.Type == "proficiencies");
        return entry == null ? new JArray() : ReadProficiencies(entry);
    }

    internal void SaveProficiencies(JArray records, string action)
    {
        var before = MainWindow.catalog.SingleOrDefault(c => c.Type == "proficiencies");
        var after = StageProficiencies(before ?? new Catalog { Type = "proficiencies" }, records);
        SaveCatalogEntry(before, after, action);
    }

    private void SaveCatalogEntry(Catalog? before, Catalog after, string action)
    {
        int index = before == null ? MainWindow.catalog.Count : MainWindow.catalog.IndexOf(before);
        int previous = projectRevision;
        int next = ++nextRevision;

        void Restore(Catalog? entry, int revision)
        {
            var catalog = MainWindow.catalog;
            if (entry == null)
                catalog.RemoveAt(index);
            else if (index == catalog.Count)
                catalog.Add(entry);
            else
                catalog[index] = entry;
            projectRevision = revision;
        }

        Restore(after, next);
        history.Add(action, () => Restore(before, previous), () => Restore(after, next));
    }
}
