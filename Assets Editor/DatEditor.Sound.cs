using System;
using System.IO;
using System.Linq;
using System.Windows;
using Assets_Editor.Audio;
using Microsoft.Win32;

namespace Assets_Editor;

public partial class DatEditor
{
    private SoundWindow soundWindow;
    private string soundFolder;
    private SoundCatalog soundSummary;

    private string FindSoundFolder()
    {
        var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(MainWindow._assetsPath));
        string folder = soundFolder ?? Path.Combine(parent?.FullName ?? MainWindow._assetsPath, "sounds");
        return File.Exists(Path.Combine(folder, SoundCatalog.CatalogName)) ? folder : null;
    }

    private uint? SoundItem => ObjectMenu.SelectedIndex == 1 && ObjListView.SelectedItems.Count == 1
        ? (ObjListView.SelectedItem as ShowList)?.Id : null;

    private void SoundTab_Selected(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            RefreshSoundTab();
    }

    internal void RefreshSoundTab()
    {
        if (SoundTab == null)
            return;
        bool visible = IsModern && ObjectMenu.SelectedIndex == 1;
        if (!visible && SoundTab.IsSelected)
            ViewTabControl.SelectedItem = PropertiesTab;
        SoundTab.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible || !SoundTab.IsSelected)
            return;
        SoundGroups.ItemsSource = null;
        EditSounds.IsEnabled = SoundItem.HasValue;
        if (SoundItem is not uint item)
        {
            SoundInfo.Text = "Select one item to edit its sound groups.";
            return;
        }
        try
        {
            string folder = FindSoundFolder();
            if (folder == null)
            {
                SoundInfo.Text = "Use Edit sound groups to locate the sounds folder.";
                return;
            }
            soundSummary ??= new SoundCatalog(folder);
            var groups = soundSummary.Bank.Groups.Where(g => g.ItemIds.Contains(item))
                .Select(g => new { g.Id, Label = $"Group {g.Id}   ·   " +
                    string.Join(", ", g.Thresholds.OrderBy(t => t.Count).Select(t => $"{t.Count}+ → #{t.LoopId}")) }).ToList();
            SoundInfo.Text = groups.Count == 0 ? $"Item {item} has no ambient sounds." :
                $"Item {item}   ·   Visible count → loop clip";
            SoundGroups.ItemsSource = groups;
            if (groups.Count != 0)
                SoundGroups.SelectedIndex = 0;
        }
        catch (Exception ex) { SoundInfo.Text = ex.Message; }
    }

    private void Sound_Click(object sender, RoutedEventArgs e)
    {
        if (!IsModern)
            return;
        try
        {
            bool fromItem = sender != SoundMenu;
            uint? group = fromItem ? SoundGroups.SelectedValue as uint? : null;
            if (soundWindow != null)
            {
                if (fromItem)
                    soundWindow.FocusItem(SoundItem, group);
                if (soundWindow.WindowState == WindowState.Minimized)
                    soundWindow.WindowState = WindowState.Normal;
                soundWindow.Activate();
                return;
            }
            string folder = soundSummary?.Folder ?? FindSoundFolder();
            if (folder == null)
            {
                var dialog = new OpenFolderDialog { Title = "Select the sounds folder containing catalog-sound.json" };
                if (dialog.ShowDialog(this) != true)
                    return;
                folder = dialog.FolderName;
            }
            soundSummary ??= new SoundCatalog(folder);
            soundFolder = folder;
            soundWindow = new SoundWindow(this, soundSummary, fromItem ? SoundItem : null, group);
            soundWindow.Closed += (_, _) => soundWindow = null;
            soundWindow.Show();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Sound Editor"); }
    }
}
