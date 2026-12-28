using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public partial class DatEditor
{
    private readonly EditHistory history = new();
    private int nextRevision;
    private ProjectEdit? projectEdit;

    private void InitializeHistory()
    {
        PreviewKeyDown += HistoryKeyDown;
        history.Changed += UpdateHistoryMenu;
        history.Status += message => StatusBar.ShowMessage(message);
        UpdateHistoryMenu();
    }

    private void UpdateHistoryMenu()
    {
        UndoMenu.IsEnabled = history.UndoName != null;
        RedoMenu.IsEnabled = history.RedoName != null;
        UndoMenu.Header = history.UndoName is { } undo ? $"Undo {undo}" : "Undo";
        RedoMenu.Header = history.RedoName is { } redo ? $"Redo {redo}" : "Redo";
    }

    private void HistoryKeyDown(object sender, KeyEventArgs e)
    {
        if (!ChatPane.IsKeyboardFocusWithin && MainContent.IsHitTestVisible && !compilingOnClose && projectEdit == null)
            history.HandleKey(e);
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => history.Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => history.Redo();

    private void History_Click(object sender, RoutedEventArgs e)
    {
        new HistoryWindow(history, () =>
        {
            history.Trim();
            foreach (var sheet in OwnedWindows.OfType<SprEditor>())
                sheet.TrimHistory();
            foreach (var studio in OwnedWindows.OfType<SpriteStudioWindow>())
                studio.ReloadProjectSprites();
        }) { Owner = this }.ShowDialog();
    }

    internal bool ApplyScriptChanges(Dictionary<Appearance, Appearance> changes, string action = "Lua script")
    {
        if (projectEdit != null || compilingOnClose)
            return false;
        var updates = new Dictionary<int, Appearance[]>();
        int found = 0;
        for (int i = 0; i < 4; i++)
        {
            var group = GroupAt(i).Group;
            var values = group.Select(item => changes.GetValueOrDefault(item, item)).ToArray();
            int changed = group.Count(changes.ContainsKey);
            if (changed == 0)
                continue;
            if (values.Select(value => value.Id).Distinct().Count() != values.Length ||
                values.Where((value, index) => value.Id != group[index].Id)
                    .Any(value => IsLegacy || value.Id < (i == 1 ? 100u : 1u)))
                return false;
            updates[i] = values;
            found += changed;
        }
        if (found != changes.Count || (hasPropertyChanges && loadedAppearance != null && changes.ContainsKey(loadedAppearance)))
            return false;

        using var edit = BeginProjectEdit(action, allGroups: true);
        int category = ObjectMenu.SelectedIndex;
        uint? selected = loadedAppearance == null ? null : changes.GetValueOrDefault(loadedAppearance, loadedAppearance).Id;
        deletingObjects = true;
        try
        {
            foreach (var (index, values) in updates)
            {
                var (group, items) = GroupAt(index);
                var rows = items.ToDictionary(item => item.Id);
                bool changedIds = false;
                for (int i = 0; i < values.Length; i++)
                {
                    if (ReferenceEquals(group[i], values[i]))
                        continue;
                    var row = rows[group[i].Id];
                    changedIds |= row.Id != values[i].Id;
                    row.Id = values[i].Id;
                    group[i] = values[i];
                }
                if (changedIds)
                    FillObjectGaps(index);
            }
            if (updates.ContainsKey(category))
                UpdateShowList(category, selected);
        }
        finally
        {
            deletingObjects = false;
        }
        if (loadedAppearance != null && changes.ContainsKey(loadedAppearance))
            LoadObjectSelection();
        return true;
    }

    // Project edits replace appearance instances. Retain only the changed records and their positions.
    private sealed record ObjectChange(int Category, (int Index, Appearance Value)[] Before,
        (int Index, Appearance Value)[] After);

    private sealed record SheetState(MainWindow.Catalog Sheet, string File, byte[] Data)
    {
        public void Restore()
        {
            Sheet.File = File;
            Sheet.PendingSheetData = Data != null && !System.IO.File.Exists(Path.Combine(MainWindow._assetsPath, File))
                ? Data : null;
        }
    }

    private sealed class ProjectEdit : IDisposable
    {
        private readonly DatEditor editor;
        private readonly string name;
        private readonly Dictionary<int, Appearance[]> groups = [];
        private readonly Dictionary<int, MemoryStream?> sprites = [];
        private readonly List<MainWindow.Catalog> catalog;
        private readonly List<SheetState> sheets = [];
        private readonly List<CatalogTransparency> transparency;
        private readonly int spriteCount;
        private readonly int category;
        private readonly uint? selection;
        private readonly int revision;
        public Dictionary<uint, uint>? ObjectMoves { get; set; }

        public ProjectEdit(DatEditor editor, string name, bool allGroups, bool objects)
        {
            this.editor = editor;
            this.name = name;
            revision = editor.projectRevision;
            category = editor.ObjectMenu.SelectedIndex;
            selection = (editor.ObjListView.SelectedItem as ShowList)?.Id;
            spriteCount = MainWindow.AllSprList.Count;
            catalog = [.. MainWindow.catalog];
            transparency = editor.CopyTransparency();
            if (allGroups)
            {
                for (int i = 0; i < 4; i++)
                    groups[i] = editor.GroupAt(i).Group.ToArray();
            }
            else if (objects)
                groups[category] = editor.ObjectGroup.Group.ToArray();
        }

        public void TrackSprite(int id)
        {
            sprites.TryAdd(id, MainWindow.SprLists.GetValueOrDefault(id));
        }

        public void TrackSheet(MainWindow.Catalog sheet)
        {
            if (sheets.Any(state => ReferenceEquals(state.Sheet, sheet)))
                return;
            sheets.Add(new SheetState(sheet, sheet.File, sheet.PendingSheetData));
        }

        public void Dispose()
        {
            if (editor.projectEditDepth > 1)
            {
                editor.projectEditDepth--;
                return;
            }
            editor.projectEditDepth = 0;
            editor.projectEdit = null;
            var changes = new List<ObjectChange>();
            foreach (var (index, original) in groups)
            {
                var current = editor.GroupAt(index).Group;
                var before = new HashSet<Appearance>(original, ReferenceEqualityComparer.Instance);
                var after = new HashSet<Appearance>(current, ReferenceEqualityComparer.Instance);
                var removed = original.Select((value, i) => (i, value)).Where(x => !after.Contains(x.value)).ToArray();
                var added = current.Select((value, i) => (i, value)).Where(x => !before.Contains(x.value)).ToArray();
                if (removed.Length + added.Length > 0)
                    changes.Add(new ObjectChange(index, removed, added));
            }
            // Compare stable snapshots. In-place sheet changes are tracked separately by TrackSheet.
            var currentCatalog = MainWindow.catalog.ToArray();
            var beforeCatalog = new HashSet<MainWindow.Catalog>(catalog, ReferenceEqualityComparer.Instance);
            var afterCatalog = new HashSet<MainWindow.Catalog>(currentCatalog, ReferenceEqualityComparer.Instance);
            var oldCatalog = catalog.Where(sheet => !afterCatalog.Contains(sheet)).ToArray();
            var newCatalog = currentCatalog.Where(sheet => !beforeCatalog.Contains(sheet)).ToArray();
            if (changes.Count == 0 && sprites.Count == 0 && sheets.Count == 0 && oldCatalog.Length + newCatalog.Length == 0)
                return;

            var newSprites = sprites.Keys.ToDictionary(id => id, id => MainWindow.SprLists.GetValueOrDefault(id));
            var newSheets = sheets.Select(s => new SheetState(s.Sheet, s.Sheet.File, s.Sheet.PendingSheetData)).ToArray();
            var newTransparency = editor.CopyTransparency();
            int newCount = MainWindow.AllSprList.Count;
            int newCategory = editor.ObjectMenu.SelectedIndex;
            uint? newSelection = (editor.ObjListView.SelectedItem as ShowList)?.Id;
            int next = editor.projectRevision = ++editor.nextRevision;
            var reverseMoves = ObjectMoves?.ToDictionary(pair => pair.Value, pair => pair.Key);

            void Restore(bool undo)
            {
                editor.RestoreProject(changes, undo, undo ? sprites : newSprites, undo ? spriteCount : newCount,
                    undo ? newCatalog : oldCatalog, undo ? oldCatalog : newCatalog, undo ? sheets : newSheets,
                    undo ? transparency : newTransparency, undo ? category : newCategory, undo ? selection : newSelection,
                    undo ? reverseMoves : ObjectMoves);
                editor.projectRevision = undo ? revision : next;
            }
            editor.history.Add(name, () => Restore(true), () => Restore(false));
            if (oldCatalog.Length + newCatalog.Length + sheets.Count > 0)
            {
                foreach (var window in editor.OwnedWindows.OfType<SprEditor>())
                    window.RefreshSheetList();
                foreach (var studio in editor.OwnedWindows.OfType<SpriteStudioWindow>())
                    studio.ReloadProjectSprites();
            }
            if (sprites.Count > 0 || sheets.Count > 0)
                editor.RefreshChangedSprites();
            else
            {
                // A row can retain its identity across replacement, including in an inactive tab.
                foreach (var change in changes)
                {
                    if (change.Before.Length == 0)
                        continue;
                    var ids = change.Before.Concat(change.After).Select(entry => entry.Value.Id).ToHashSet();
                    foreach (var row in editor.GroupAt(change.Category).Items)
                        if (ids.Contains(row.Id))
                            editor.thumbnails.Remove(row);
                }
                if (changes.Count > 0)
                    editor.thumbnails.Refresh(editor.ObjListView, editor.AnimateSelectedListItem);
            }
            groups.Clear();
            catalog.Clear();
        }
    }

    private int projectEditDepth;

    internal IDisposable BeginProjectEdit(string name, bool allGroups = false, bool objects = true)
    {
        if (projectEdit != null)
            throw new InvalidOperationException("An edit is already in progress.");
        projectEditDepth = 1;
        return projectEdit = new ProjectEdit(this, name, allGroups, objects);
    }

    internal IDisposable JoinOrBeginProjectEdit(string name, bool allGroups = false, bool objects = true)
    {
        if (projectEdit != null)
        {
            projectEditDepth++;
            return new ProjectEditJoin(this);
        }
        return BeginProjectEdit(name, allGroups, objects);
    }

    internal void SetSprite(int id, MemoryStream stream)
    {
        projectEdit?.TrackSprite(id);
        MainWindow.SprLists[id] = stream;
    }

    internal void TrackSheet(MainWindow.Catalog sheet)
    {
        projectEdit?.TrackSheet(sheet);
    }

    private sealed class ProjectEditJoin : IDisposable
    {
        private DatEditor editor;

        public ProjectEditJoin(DatEditor editor) => this.editor = editor;

        public void Dispose()
        {
            if (editor == null)
                return;
            editor.projectEditDepth--;
            editor = null;
        }
    }

    private void RefreshChangedSprites()
    {
        spriteThumbnails.Clear();
        thumbnails.Clear();
        RefreshFrameList();
        InternalUpdateThingPreview();
        RefreshAssetThumbnails();
    }

    private List<CatalogTransparency> CopyTransparency() => transparentSheets.Select(entry =>
        new CatalogTransparency(entry.Catalog, entry.SpriteIds, entry.AlphaValue, entry.ObjectType, entry.ObjectId)
        { BaseAlpha = entry.BaseAlpha }).ToList();

    private void RestoreProject(List<ObjectChange> changes, bool undo, Dictionary<int, MemoryStream?> sprites,
        int spriteCount, MainWindow.Catalog[] remove, MainWindow.Catalog[] add, IEnumerable<SheetState> sheets,
        List<CatalogTransparency> transparency, int category, uint? selection, Dictionary<uint, uint>? moves)
    {
        foreach (var sheet in remove)
            MainWindow.catalog.Remove(sheet);
        MainWindow.catalog.AddRange(add);
        foreach (var state in sheets)
            state.Restore();
        foreach (var (id, stream) in sprites)
        {
            if (stream == null && id >= spriteCount)
            {
                MainWindow.SprLists.TryRemove(id, out _);
                MainWindow.MainSprStorage?.Sprites.Remove((uint)id);
            }
            else
            {
                MainWindow.SprLists[id] = stream!;
                if (MainWindow.MainSprStorage != null && stream != null)
                {
                    MainWindow.MainSprStorage.Sprites[(uint)id] = new Sprite
                    {
                        ID = (uint)id,
                        Transparent = MainWindow.MainSprStorage.Transparency,
                        MemoryStream = stream,
                    };
                }
            }
        }
        transparentSheets = transparency.Select(entry =>
            new CatalogTransparency(entry.Catalog, entry.SpriteIds, entry.AlphaValue, entry.ObjectType, entry.ObjectId)
            { BaseAlpha = entry.BaseAlpha }).ToList();
        if (sprites.Count > 0 || sheets.Any())
        {
            spriteThumbnails.Clear();
            thumbnails.Clear();
            var list = MainWindow.AllSprList;
            if (list.Count > spriteCount)
                list.RemoveRange(spriteCount, list.Count - spriteCount);
            while (list.Count < spriteCount)
                list.Add(new ShowList { Id = (uint)list.Count });
            foreach (int id in sprites.Keys)
            {
                if ((uint)id < (uint)list.Count)
                    list[id].ClearThumbnail();
            }
            CollectionViewSource.GetDefaultView(SprListView.ItemsSource).Refresh();
        }
        foreach (var window in OwnedWindows.OfType<SprEditor>())
        {
            window.RefreshSheetList();
            window.RefreshSheetAfterHistory(sprites.Keys);
        }
        foreach (var studio in OwnedWindows.OfType<SpriteStudioWindow>())
            studio.ReloadProjectSprites();
        if (changes.Count > 0)
        {
            thumbnails.Clear();
            deletingObjects = true;
            try
            {
                foreach (var change in changes)
                {
                    var (group, items) = GroupAt(change.Category);
                    var removed = undo ? change.After : change.Before;
                    var added = undo ? change.Before : change.After;
                    for (int i = removed.Length - 1; i >= 0; i--)
                        group.RemoveAt(removed[i].Index);
                    foreach (var (index, value) in added)
                        group.Insert(index, value);
                    var removedIds = removed.Select(pair => pair.Value.Id).ToHashSet();
                    var addedIds = added.Select(pair => pair.Value.Id).ToHashSet();
                    for (int i = items.Count - 1; i >= 0; i--)
                        if (removedIds.Contains(items[i].Id) && !addedIds.Contains(items[i].Id))
                            items.RemoveAt(i);
                    foreach (var (index, value) in added)
                        if (!removedIds.Contains(value.Id))
                            items.Insert(Math.Min(index, items.Count), new ShowList { Id = value.Id });
                }
                ObjectMenu.SelectedIndex = category;
                if (moves != null)
                    foreach (var item in ExportGroup)
                        item.Id = moves.GetValueOrDefault(item.Id, item.Id);
                UpdateShowList(category, selection);
            }
            finally
            {
                deletingObjects = false;
            }
            LoadObjectSelection();
        }
        else if (isObjectLoaded)
            InternalUpdateThingPreview();
        RefreshAssetThumbnails();
    }
}
