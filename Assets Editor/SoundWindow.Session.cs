using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Assets_Editor.Audio;
using Assets_Editor.StaticAssets;

namespace Assets_Editor;

public partial class SoundWindow
{
    private readonly ObjectThumbnails thumbnails = new();
    private CheckBox membership;
    private Action<string> setClip;
    private Button activeButton;
    private DatEditor Editor => (DatEditor)Owner;

    private void SetupSession()
    {
        LeftWidth.Width = new GridLength(MainWindow.SettingsList.SoundListWidth);
        SizeChanged += (_, _) => LimitColumns();
        Closed += (_, _) =>
        {
            StopPlayback();
            clock.Stop();
            thumbnails.Clear();
            if (LeftWidth.ActualWidth <= 0) return;
            MainWindow.SettingsList.SoundListWidth = LeftWidth.ActualWidth;
            RememberRight();
            MainWindow.SaveEditorSettings();
        };
        preview.Started += Started;
        clock.Tick += (_, _) =>
        {
            if (!catalog.Dirty && Pending.Text.Length > 0) Pending.Text = "";
            UpdatePlayback();
            sceneWindow?.Animate();
        };
        clock.Start();
    }

    private void LimitColumns()
    {
        var space = Math.Max(360, ActualWidth - 525);
        LeftWidth.MaxWidth = space * (section == 3 ? 0.54 : 1);
        RightWidth.MaxWidth = space * 0.46;
    }

    private void RememberRight()
    {
        if (RightWidth.Width.Value > 0 && RightWidth.ActualWidth > 0)
            MainWindow.SettingsList.SoundItemsWidth = RightWidth.ActualWidth;
    }

    private void SetupPanels()
    {
        LimitColumns();
        RememberRight();
        membership = null;
        thumbnails.Clear();
        Members.ItemsSource = null;
        ItemPane.Visibility = RightSplitter.Visibility = section == 3 ? Visibility.Visible : Visibility.Collapsed;
        RightWidth.MinWidth = section == 3 ? 150 : 0;
        RightWidth.Width = new GridLength(section == 3 ? MainWindow.SettingsList.SoundItemsWidth : 0);
        Pending.Text = catalog.Dirty ? "Pending compilation" : "";
        Editor?.RefreshSoundTab();
    }

    internal void FocusItem(uint? id, uint? group)
    {
        item = id;
        section = 3;
        Reload(Bank.Groups.FirstOrDefault(g => g.Id == group));
    }

    private void Compile(object sender, RoutedEventArgs e)
    {
        bool dirty = catalog.Dirty;
        if (!Try(catalog.Save)) return;
        Pending.Text = "";
        Status.Text = dirty ? "Saved entries compiled." : "No saved changes to compile.";
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    private void Navigate(int delta)
    {
        if (delta < 0 ? !catalog.CanUndo : !catalog.CanRedo) return;
        uint? id = current?.Entry.Id;
        catalog.Navigate(delta);
        Reload(Records.Cast<ISoundEntry>().FirstOrDefault(x => x.Id == id));
    }

    private void Shortcut(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.S && current != null) Save(sender, e);
        else if (e.Key == Key.Z) Navigate(-1);
        else if (e.Key == Key.Y) Navigate(1);
        else return;
        e.Handled = true;
    }

    private void RefreshMembers()
    {
        thumbnails.Clear();
        var group = (ItemAmbience)draft;
        if (membership != null) membership.IsChecked = group.ItemIds.Contains(item.Value);
        var ids = group.ItemIds.ToHashSet();
        var names = MainWindow.appearances.Object.Where(x => ids.Contains(x.Id)).ToDictionary(x => x.Id);
        Members.ItemsSource = group.ItemIds.OrderBy(id => id).Select(id => new ShowList
            { Id = id, Name = names.TryGetValue(id, out var a) ? a.Name : "(missing)" }).ToList();
        MemberScroll(null, null);
        RefreshScene();
    }

    private void MemberScroll(object sender, ScrollChangedEventArgs e) =>
        thumbnails.Refresh(Members, row =>
        {
            var frame = MainWindow.appearances.Object.FirstOrDefault(a => a.Id == row.Id)?.FrameGroup.FirstOrDefault();
            if (frame != null) Editor.LoadAppearanceThumbnail(thumbnails, row, frame, 1);
        });

    private void IncludeItems(uint[] ids)
    {
        if (draft is not ItemAmbience group) return;
        foreach (var id in ids)
            if (!group.ItemIds.Contains(id)) group.ItemIds.Add(id);
        RefreshMembers();
        if (ids.Length > 0 && Members.Items.Cast<ShowList>().FirstOrDefault(row => row.Id == ids[^1]) is { } target)
            Members.ScrollIntoView(target);
    }

    private void AddItem(object sender, RoutedEventArgs e)
    {
        if (draft is not ItemAmbience) return;
        var picker = new BestiaryOutfitPicker(this, Editor, new Outfit { ItemId = 0 }, true);
        if (picker.ShowDialog() == true) IncludeItems([picker.SelectedId]);
    }

    private void RemoveItems(object sender, RoutedEventArgs e)
    {
        if (draft is not ItemAmbience group) return;
        foreach (ShowList row in Members.SelectedItems) group.ItemIds.Remove(row.Id);
        RefreshMembers();
    }

    private bool Accept(DragEventArgs e) =>
        section == 3 && draft is ItemAmbience && new Rect(ItemPane.RenderSize).Contains(e.GetPosition(ItemPane)) && e.Data.GetDataPresent("DatEditor.SoundItems") ||
        section == 0 && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths &&
        paths.All(p => p.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase));

    private void DragOverSound(object sender, DragEventArgs e)
    {
        if (movingTrack != null)
        {
            TrackDragOver(sender, e);
            return;
        }
        e.Effects = Accept(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropSound(object sender, DragEventArgs e)
    {
        if (movingTrack != null)
        {
            TrackDrop(sender, e);
            return;
        }
        DragOverSound(sender, e);
        if (e.Effects == DragDropEffects.None) return;
        if (section == 3)
            IncludeItems((uint[])e.Data.GetData("DatEditor.SoundItems"));
        else Try(() =>
        {
            var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (paths.Length == 1 && new Rect(Form.RenderSize).Contains(e.GetPosition(Form)) && draft is Clip)
            {
                setClip(paths[0]);
                return;
            }
            var clips = paths.Select(path => new Clip { Filename = catalog.Import(path),
                OriginalFilename = Path.GetFileName(path) }).ToArray();
            Insert(clips[0]);
            extraClips = clips.Skip(1).ToArray();
            Status.Text = $"Save to add {clips.Length} imported clip(s).";
        });
    }
}
