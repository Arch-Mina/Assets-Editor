using Assets_Editor.Editor.Import;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Media;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor
{
    public sealed class ImportManagerViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly DatEditor _editor;
        private ImportSession _session;
        private string _clientPath = string.Empty;
        private int _loadProgress;
        private int _diffProgress;
        private string _statusMessage = "Open another client folder to begin. Legacy projects need Tibia.dat + Tibia.spr; modern projects need catalog-content.json.";
        private bool _importOnSelect;
        private int _selectedCategoryIndex;
        private string _selectedAppearanceInfo = string.Empty;
        private string _diffFilter = AllFilter;
        private const string AllFilter = "All";

        private readonly ObservableCollection<ShowList>[] _objectRows =
        {
            new(), new(), new(), new(),
        };

        private List<AppearanceDiff> _diffResults = [];
        private int _diffCountNew;
        private int _diffCountChanged;
        private int _diffCountRemoved;
        private int _diffCountIdentical;
        private int _compareGeneration;

        public ImportManagerViewModel(DatEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public string ClientPath
        {
            get => _clientPath;
            private set => Set(ref _clientPath, value);
        }

        public int LoadProgress
        {
            get => _loadProgress;
            private set => Set(ref _loadProgress, value);
        }

        public int DiffProgress
        {
            get => _diffProgress;
            private set => Set(ref _diffProgress, value);
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set => Set(ref _statusMessage, value);
        }

        public bool ImportOnSelect
        {
            get => _importOnSelect;
            set => Set(ref _importOnSelect, value);
        }

        public int SelectedCategoryIndex
        {
            get => _selectedCategoryIndex;
            set
            {
                if (Set(ref _selectedCategoryIndex, value))
                    OnPropertyChanged(nameof(CurrentObjectRows));
            }
        }

        public string SelectedAppearanceInfo
        {
            get => _selectedAppearanceInfo;
            set => Set(ref _selectedAppearanceInfo, value);
        }

        public string DiffFilter
        {
            get => _diffFilter;
            set
            {
                if (Set(ref _diffFilter, value))
                    RebuildDiffRows();
            }
        }

        public IReadOnlyList<string> DiffFilters { get; } = [AllFilter, "New", "Changed", "Removed", "Identical"];

        public int DiffCountNew
        {
            get => _diffCountNew;
            private set => Set(ref _diffCountNew, value);
        }

        public int DiffCountChanged
        {
            get => _diffCountChanged;
            private set => Set(ref _diffCountChanged, value);
        }

        public int DiffCountRemoved
        {
            get => _diffCountRemoved;
            private set => Set(ref _diffCountRemoved, value);
        }

        public int DiffCountIdentical
        {
            get => _diffCountIdentical;
            private set => Set(ref _diffCountIdentical, value);
        }

        public string DiffLegend =>
            _diffResults.Count == 0
                ? "Run Compare after opening another client folder. Green = only in import. Orange = same id, different art or flags. Red = only in your project."
                : $"New {DiffCountNew} · Changed {DiffCountChanged} · Removed {DiffCountRemoved} · Identical {DiffCountIdentical} (hidden in All)";

        public ObservableCollection<ShowList> CurrentObjectRows =>
            _selectedCategoryIndex >= 0 && _selectedCategoryIndex < _objectRows.Length
                ? _objectRows[_selectedCategoryIndex]
                : null;

        public IReadOnlyList<ShowList> SpriteRows => _session?.AllSprList;
        public ObservableCollection<DiffRowViewModel> DiffRows { get; } = [];
        public bool HasSession => _session != null;
        public ImportSession Session => _session;

        public Appearance ObjectAppearanceAt(int index)
        {
            if (_session == null) return null;
            var lane = AppearanceLanes.Lane(_session.Appearances, _selectedCategoryIndex);
            return lane != null && index >= 0 && index < lane.Count ? lane[index] : null;
        }

        public AppearanceDiff DiffAt(int index) =>
            index >= 0 && index < DiffRows.Count ? DiffRows[index].Diff : null;

        public MemoryStream ImportSpriteStream(uint id) => _session?.GetSpriteStream(id);
        public bool ImportHasSpriteId(uint id) => _session?.HasSpriteId(id) ?? false;

        public ImageSource RenderAppearanceThumbnail(Appearance appearance, bool fromImport, int menuIndex)
        {
            if (appearance?.FrameGroup == null || appearance.FrameGroup.Count == 0)
                return null;

            try
            {
                if (fromImport)
                {
                    if (_session == null) return null;
                    if (_session.IsModern)
                        return _editor.CreateModernAppearancePreview(appearance, menuIndex, id => _session.GetSpriteStream(id));

                    return Utils.BitmapToBitmapImage(LegacyAppearance.GetObjectImage(appearance, _session.LegacyStorage));
                }

                if (_editor.IsModern)
                    return _editor.CreateModernAppearancePreview(appearance, menuIndex, id => _editor.GetPreviewSpriteStream(id));

                return Utils.BitmapToBitmapImage(LegacyAppearance.GetObjectImage(appearance, MainWindow.MainSprStorage));
            }
            catch
            {
                return null;
            }
        }

        public void RenderDiffThumbnails(DiffRowViewModel row)
        {
            if (row?.Diff == null) return;
            AppearanceDiff diff = row.Diff;
            row.ImportThumb = diff.Import != null ? RenderAppearanceThumbnail(diff.Import, fromImport: true, diff.MenuIndex) : null;
            row.MainThumb = diff.Main != null ? RenderAppearanceThumbnail(diff.Main, fromImport: false, diff.MenuIndex) : null;
        }

        public async Task<bool> LoadClientAsync(string folderPath)
        {
            Reset();
            ClientPath = folderPath ?? string.Empty;

            var progress = new Progress<int>(value => LoadProgress = value);
            ImportSession session;
            try
            {
                bool modern = _editor.IsModern;
                session = await Task.Run(() => ImportSession.Load(folderPath, modern, progress));
            }
            catch (Exception ex)
            {
                Reset();
                string message = ex.Message;
                if (ex.InnerException != null)
                    message += " — " + ex.InnerException.Message;
                StatusMessage = "Failed to load client: " + message;
                return false;
            }

            _session = session;
            for (int menu = 0; menu < AppearanceLanes.Count; menu++)
            {
                var lane = AppearanceLanes.Lane(_session.Appearances, menu);
                if (lane == null) continue;
                foreach (var appearance in lane)
                    _objectRows[menu].Add(new ShowList { Id = appearance.Id });
            }

            OnPropertyChanged(nameof(SpriteRows));
            OnPropertyChanged(nameof(CurrentObjectRows));
            OnPropertyChanged(nameof(HasSession));
            LoadProgress = 100;
            string kind = _session.IsModern ? "modern" : "legacy";
            StatusMessage = $"Loaded {Path.GetFileName(folderPath?.TrimEnd('\\', '/'))} ({kind}): " +
                            $"{_session.Appearances.Outfit.Count} outfits, {_session.Appearances.Object.Count} items, " +
                            $"{_session.Appearances.Effect.Count} effects, {_session.Appearances.Missile.Count} missiles, " +
                            $"{_session.AllSprList.Count} sprites.";
            return true;
        }

        public void Reset()
        {
            _compareGeneration++;
            _session?.Dispose();
            _session = null;
            foreach (var rows in _objectRows)
                rows.Clear();
            _diffResults = [];
            DiffRows.Clear();
            DiffCountNew = DiffCountChanged = DiffCountRemoved = DiffCountIdentical = 0;
            OnPropertyChanged(nameof(DiffLegend));
            LoadProgress = 0;
            DiffProgress = 0;
            SelectedAppearanceInfo = string.Empty;
            SelectedCategoryIndex = 0;
            OnPropertyChanged(nameof(SpriteRows));
            OnPropertyChanged(nameof(CurrentObjectRows));
            OnPropertyChanged(nameof(HasSession));
        }

        public void Dispose() => Reset();

        public void ImportObjects(IList<ShowList> selectedRows)
        {
            if (_session == null || selectedRows == null || selectedRows.Count == 0) return;
            var lane = AppearanceLanes.Lane(_session.Appearances, _selectedCategoryIndex);
            if (lane == null) return;

            var imported = new List<Appearance>();
            foreach (var row in selectedRows)
            {
                Appearance source = lane.FirstOrDefault(appearance => appearance.Id == row.Id);
                if (source != null)
                    imported.Add(source);
            }
            if (imported.Count == 0) return;

            try
            {
                _session.ValidateSprites(imported);
                _editor.AddImportedAppearances(imported, _selectedCategoryIndex, id => _session.GetSpriteStream(id));
                StatusMessage = $"Imported {imported.Count} {CategoryNoun(_selectedCategoryIndex)}(s).";
            }
            catch (Exception ex)
            {
                StatusMessage = "Import failed: " + ex.Message;
            }
        }

        public void ImportSpriteRows(IList<ShowList> selectedRows)
        {
            if (_session == null || selectedRows == null || selectedRows.Count == 0) return;
            var streams = selectedRows
                .Where(row => _session.IsModern || row.Id != 0)
                .Select(row => _session.GetSpriteStream(row.Id))
                .ToList();
            if (streams.Count == 0) return;

            try
            {
                _editor.AddImportedSpriteStreams(streams);
                StatusMessage = $"Imported {streams.Count} sprite(s).";
            }
            catch (Exception ex)
            {
                StatusMessage = "Sprite import failed: " + ex.Message;
            }
        }

        public ImageSource ImportObdFile(string path, bool alsoImport)
        {
            var objectSprList = new System.Collections.Concurrent.ConcurrentDictionary<int, MemoryStream>();
            Appearance appearance = ObdDecoder.Load(path, ref objectSprList);
            if (appearance == null)
            {
                StatusMessage = "Could not decode the selected .obd file.";
                return null;
            }

            ImageSource preview = Utils.BitmapToBitmapImage(LegacyAppearance.GetObjectImage(appearance, objectSprList));
            if (!alsoImport)
            {
                StatusMessage = $"Previewing {Path.GetFileName(path)}. Check Import on open to add it to the project.";
                return preview;
            }

            try
            {
                if (_editor.IsModern)
                {
                    using var edit = _editor.BeginProjectEdit("import obd", allGroups: true);
                    _editor.InternalImportOBD(path);
                    int menuIndex;
                    try { menuIndex = AppearanceLanes.MenuIndexForType(appearance.AppearanceType); }
                    catch { menuIndex = 1; }
                    _editor.ObjectMenu.SelectedIndex = menuIndex;
                    _editor.UpdateShowList(menuIndex);
                    _editor.RefreshSpriteStudioViews();
                }
                else
                {
                    int menuIndex;
                    try { menuIndex = AppearanceLanes.MenuIndexForType(appearance.AppearanceType); }
                    catch { menuIndex = 1; }
                    _editor.AddImportedAppearances(
                        [appearance],
                        menuIndex,
                        id => objectSprList.TryGetValue((int)id, out MemoryStream stream) ? stream : null);
                }
                StatusMessage = $"Imported {Path.GetFileName(path)}.";
            }
            catch (Exception ex)
            {
                StatusMessage = "OBD import failed: " + ex.Message;
            }

            return preview;
        }

        public async Task<int> CheckDiffAsync()
        {
            if (_session == null)
            {
                StatusMessage = "Open a client first.";
                return 0;
            }

            DiffProgress = 0;
            StatusMessage = "Comparing…";
            int generation = ++_compareGeneration;
            var progress = new Progress<int>(value =>
            {
                DiffProgress = value;
                if (value < 100)
                    StatusMessage = $"Comparing… {value}%";
            });
            ImportSession session = _session;
            try
            {
                Appearances hostAppearances = MainWindow.appearances;
                List<AppearanceDiff> results = await Task.Run(() =>
                {
                    Appearances host = hostAppearances.Clone();
                    return ClientDiffService.Compare(host, id => MainWindow.MainSprStorage.ReadForCompare((uint)id), session, progress);
                });
                if (generation != _compareGeneration || !ReferenceEquals(_session, session))
                    return 0;
                _diffResults = results;
                DiffCountNew = results.Count(row => row.Kind == DiffKind.New);
                DiffCountChanged = results.Count(row => row.Kind == DiffKind.Changed);
                DiffCountRemoved = results.Count(row => row.Kind == DiffKind.Removed);
                DiffCountIdentical = results.Count(row => row.Kind == DiffKind.Identical);
                RebuildDiffRows();
                DiffProgress = 100;
                OnPropertyChanged(nameof(DiffLegend));
                StatusMessage = $"Compare: {DiffCountNew} new, {DiffCountChanged} changed, {DiffCountRemoved} removed, {DiffCountIdentical} identical.";
                return DiffCountNew + DiffCountChanged + DiffCountRemoved;
            }
            catch (Exception ex)
            {
                DiffProgress = 0;
                StatusMessage = "Compare failed: " + ex.Message;
                return 0;
            }
        }

        private bool PassesFilter(AppearanceDiff diff) => _diffFilter switch
        {
            "New" => diff.Kind == DiffKind.New,
            "Changed" => diff.Kind == DiffKind.Changed,
            "Removed" => diff.Kind == DiffKind.Removed,
            "Identical" => diff.Kind == DiffKind.Identical,
            _ => diff.Kind != DiffKind.Identical,
        };

        private void RebuildDiffRows()
        {
            DiffRows.Clear();
            foreach (var diff in _diffResults.Where(PassesFilter))
                DiffRows.Add(new DiffRowViewModel(diff));
        }

        public void ImportAllNew()
        {
            if (_session == null) return;
            int total = 0;
            try
            {
                _session.ValidateSprites(_diffResults.Where(diff => diff.Kind == DiffKind.New).Select(diff => diff.Import));
                using var edit = _editor.BeginProjectEdit("import new appearances", allGroups: true);
                foreach (var laneGroup in _diffResults
                             .Where(diff => diff.Kind == DiffKind.New && diff.Import != null)
                             .GroupBy(diff => diff.MenuIndex))
                {
                    if (!AppearanceLanes.IsValid(laneGroup.Key)) continue;
                    var imported = laneGroup.Select(diff => diff.Import).ToList();
                    if (imported.Count == 0) continue;
                    _editor.AddImportedAppearances(imported, laneGroup.Key, id => _session.GetSpriteStream(id));
                    total += imported.Count;
                }
                StatusMessage = total > 0 ? $"Imported {total} new appearance(s)." : "No new appearances to import.";
            }
            catch (Exception ex)
            {
                StatusMessage = "Import failed: " + ex.Message;
            }
        }

        public void ReplaceAllChanged()
        {
            if (_session == null) return;
            try
            {
                int replaced = 0;
                _session.ValidateSprites(_diffResults.Where(diff => diff.Kind == DiffKind.Changed).Select(diff => diff.Import));
                using var edit = _editor.BeginProjectEdit("replace changed objects", allGroups: true);
                foreach (var diff in _diffResults.Where(diff => diff.Kind == DiffKind.Changed && diff.Import != null && diff.Main != null))
                {
                    Appearance target = AppearanceLanes.Lane(MainWindow.appearances, diff.MenuIndex)?
                        .FirstOrDefault(appearance => appearance.Id == diff.Id) ?? diff.Main;
                    if (_editor.ReplaceAppearanceInPlace(diff.MenuIndex, target, diff.Import, id => _session.GetSpriteStream(id)))
                        replaced++;
                }
                _editor.FinishImportReplace(replaced);
                StatusMessage = replaced > 0 ? $"Replaced {replaced} object(s) in place." : "Nothing replaced.";
            }
            catch (Exception ex)
            {
                StatusMessage = "Replace failed: " + ex.Message;
            }
        }

        public void ApplySelectedDiffs(IList<DiffRowViewModel> selectedRows)
        {
            if (_session == null) return;
            if (selectedRows == null || selectedRows.Count == 0)
            {
                StatusMessage = "Select one or more compare rows first.";
                return;
            }

            var diffs = selectedRows.Select(row => row.Diff).Where(diff => diff != null).ToList();
            int imported = 0;
            int replaced = 0;
            try
            {
                _session.ValidateSprites(diffs.Where(diff => diff.Kind is DiffKind.New or DiffKind.Changed).Select(diff => diff.Import));
                using var edit = _editor.BeginProjectEdit("apply selected diffs", allGroups: true);
                foreach (var laneGroup in diffs
                             .Where(diff => diff.Kind == DiffKind.New && diff.Import != null)
                             .GroupBy(diff => diff.MenuIndex))
                {
                    if (!AppearanceLanes.IsValid(laneGroup.Key)) continue;
                    var list = laneGroup.Select(diff => diff.Import).ToList();
                    if (list.Count == 0) continue;
                    _editor.AddImportedAppearances(list, laneGroup.Key, id => _session.GetSpriteStream(id));
                    imported += list.Count;
                }

                foreach (var diff in diffs.Where(diff => diff.Kind == DiffKind.Changed && diff.Import != null && diff.Main != null))
                {
                    Appearance target = AppearanceLanes.Lane(MainWindow.appearances, diff.MenuIndex)?
                        .FirstOrDefault(appearance => appearance.Id == diff.Id) ?? diff.Main;
                    if (_editor.ReplaceAppearanceInPlace(diff.MenuIndex, target, diff.Import, id => _session.GetSpriteStream(id)))
                        replaced++;
                }
                _editor.FinishImportReplace(replaced);
            }
            catch (Exception ex)
            {
                StatusMessage = "Apply failed: " + ex.Message;
                return;
            }

            StatusMessage = imported == 0 && replaced == 0
                ? "Nothing applied. Selected rows are Removed or Identical."
                : $"Applied selection: imported {imported}, replaced {replaced}.";
        }

        public void ApplyPendingImportReplace(PendingImportReplace op)
        {
            if (op == null || _session == null || op.SourceIndices == null || op.TargetAppearances == null)
                return;
            if (_selectedCategoryIndex != op.SourceCategoryIndex ||
                _selectedCategoryIndex != _editor.ObjectMenu.SelectedIndex)
            {
                StatusMessage = "You can only replace objects of the same type.";
                return;
            }

            var sourceLane = AppearanceLanes.Lane(_session.Appearances, _selectedCategoryIndex);
            if (sourceLane == null) return;

            try
            {
                _session.ValidateSprites(op.SourceIndices.Where(i => i >= 0 && i < sourceLane.Count).Select(i => sourceLane[i]));
            }
            catch (InvalidDataException ex)
            {
                StatusMessage = "Replace failed: " + ex.Message;
                return;
            }

            int replaced = 0;
            using var edit = _editor.BeginProjectEdit("replace objects", allGroups: true);
            for (int i = 0; i < op.SourceIndices.Count && i < op.TargetAppearances.Count; i++)
            {
                int sourceIndex = op.SourceIndices[i];
                if (sourceIndex < 0 || sourceIndex >= sourceLane.Count) continue;
                if (_editor.ReplaceAppearanceInPlace(_selectedCategoryIndex, op.TargetAppearances[i], sourceLane[sourceIndex], id => _session.GetSpriteStream(id)))
                    replaced++;
            }
            _editor.FinishImportReplace(replaced);
            StatusMessage = replaced > 0 ? $"Replaced {replaced} object(s) in place." : "Nothing replaced.";
        }

        public string DescribeDiff(AppearanceDiff diff)
        {
            if (diff == null) return string.Empty;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"{diff.TypeLabel} #{diff.Id} — {diff.KindLabel}");
            if (!string.IsNullOrWhiteSpace(diff.Summary))
                sb.AppendLine($"Difference: {diff.Summary}");
            sb.AppendLine();

            switch (diff.Kind)
            {
                case DiffKind.New:
                    sb.AppendLine("Only in the imported client folder.");
                    sb.AppendLine("Use Import New or Apply Selected to add it.");
                    sb.AppendLine();
                    AppendAppearanceBlock(sb, "Imported client", diff.Import);
                    break;
                case DiffKind.Removed:
                    sb.AppendLine("Only in your open project.");
                    sb.AppendLine("Compare does not delete anything automatically.");
                    sb.AppendLine();
                    AppendAppearanceBlock(sb, "Your project", diff.Main);
                    break;
                case DiffKind.Changed:
                    sb.AppendLine("Same id in both clients, but sprite pixels, layout, name, and/or flags differ.");
                    sb.AppendLine("Use Replace Changed or Apply Selected to overwrite your project copy.");
                    sb.AppendLine();
                    AppendAppearanceBlock(sb, "Imported client", diff.Import);
                    sb.AppendLine();
                    AppendAppearanceBlock(sb, "Your project", diff.Main);
                    break;
                default:
                    sb.AppendLine("Sprites and flags match on both sides.");
                    AppendAppearanceBlock(sb, "Imported client", diff.Import ?? diff.Main);
                    break;
            }
            return sb.ToString();
        }

        private static void AppendAppearanceBlock(System.Text.StringBuilder sb, string heading, Appearance appearance)
        {
            sb.AppendLine($"-- {heading} --");
            if (appearance == null)
            {
                sb.AppendLine("(no appearance data)");
                return;
            }
            sb.AppendLine($"Id: {appearance.Id}   Type: {appearance.AppearanceType}");
            if (!string.IsNullOrEmpty(appearance.Name)) sb.AppendLine($"Name: {appearance.Name}");
            sb.AppendLine($"Frame groups: {appearance.FrameGroup.Count}");
            for (int i = 0; i < appearance.FrameGroup.Count; i++)
            {
                var info = appearance.FrameGroup[i].SpriteInfo;
                sb.AppendLine($"  [{i}] {info.SpriteId.Count} sprites, {info.PatternWidth}x{info.PatternHeight} patterns, " +
                              $"layers {info.Layers}, anim phases {(info.Animation?.SpritePhase.Count ?? 0)}");
            }
            if (appearance.Flags != null) sb.AppendLine().AppendLine("Flags:").AppendLine(appearance.Flags.ToString());
        }

        private static string CategoryNoun(int menuIndex) => menuIndex switch
        {
            0 => "outfit",
            1 => "item",
            2 => "effect",
            3 => "missile",
            _ => "object",
        };

        private bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(name);
            return true;
        }

        private void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
