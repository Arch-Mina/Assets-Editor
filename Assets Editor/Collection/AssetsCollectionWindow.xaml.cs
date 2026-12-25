using System;
using System.Collections.Generic;
using Assets_Editor;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor.Collection
{
    /// <summary>
    /// Standalone browser for the Assets Collection. Shows entries grouped by
    /// kind tab (Outfits / Items / Effects / Missiles), with a tag filter on
    /// the left, a wrap grid in the middle, and a tag
    /// editor + remove/import controls on the right.
    ///
    /// <para>
    /// The window is driven by an instance of <see cref="CollectionStore"/> and
    /// talks back to the owning <see cref="DatEditor"/> only when the user
    /// clicks "Import to Project" — all other operations are store-local so the
    /// editor's appearances/sprite lists stay untouched.
    /// </para>
    ///
    /// <para>
    /// Thumbnails are static first-frame renders of <see cref="Appearance.SpriteData"/>.
    /// This keeps the window cheap for large collections; if full per-frame
    /// animation is ever needed it can slot into the same VM without changing
    /// anything else.
    /// </para>
    /// </summary>
    public partial class AssetsCollectionWindow : Window
    {
        private readonly DatEditor _host;
        private readonly CollectionStore _store;
        private readonly List<CollectionItemVm> _allItems = new();
        private readonly ObservableCollection<CollectionItemVm> _visibleItems = new();

        private readonly Dictionary<string, bool?> _tagFilterStates =
            new(StringComparer.OrdinalIgnoreCase);

        private bool _rebuildingFilters;

        public AssetsCollectionWindow(DatEditor host, CollectionStore store)
        {
            InitializeComponent();

            _host = host ?? throw new ArgumentNullException(nameof(host));
            _store = store ?? throw new ArgumentNullException(nameof(store));

            EntriesList.ItemsSource = _visibleItems;
            EntriesList.PreviewMouseLeftButtonDown += EntriesList_PreviewMouseLeftButtonDown;
            EntriesList.PreviewMouseLeftButtonUp += EntriesList_PreviewMouseLeftButtonUp;
            EntriesList.MouseMove += EntriesList_MouseMove;
            Closed += (_, _) => StopAllAnimations();

            BuildAllItems();
            RebuildFilterChips();
            ApplyFilters();
        }

        private void StopAllAnimations()
        {
            foreach (var item in _allItems)
                item.StopAnimation();
        }

        // ----------------------------------------------------------------------
        // Load + filter
        // ----------------------------------------------------------------------

        private void BuildAllItems()
        {
            _allItems.Clear();
            var ordered = _store.Entries
                .OrderByDescending(e => e.DateAdded)
                .ThenBy(e => e.Hash, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in ordered)
                _allItems.Add(new CollectionItemVm(entry));
        }

        /// <summary>
        /// Rebuild the three-state tag filter list from the union of every
        /// tag on every entry. States: unchecked = ignore, checked = must
        /// have, indeterminate = must not have. Keeps prior states when tags
        /// remain available and drops states for tags that disappeared.
        /// </summary>
        private void RebuildFilterChips()
        {
            var tagCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in _allItems)
                foreach (var tag in item.Entry.Tags)
                    tagCounts[tag] = tagCounts.TryGetValue(tag, out int c) ? c + 1 : 1;

            // Drop filter states for tags that no longer exist on any entry.
            foreach (var gone in _tagFilterStates.Keys.Where(t => !tagCounts.ContainsKey(t)).ToList())
                _tagFilterStates.Remove(gone);

            _rebuildingFilters = true;
            try
            {
                FilterTagsPanel.Items.Clear();
                foreach (var kv in tagCounts.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                {
                    bool? state = _tagFilterStates.TryGetValue(kv.Key, out var s) ? s : false;
                    var cb = new CheckBox
                    {
                        Content = $"{kv.Key} ({kv.Value})",
                        Tag = kv.Key,
                        IsThreeState = true,
                        IsChecked = state,
                        Margin = new Thickness(0, 2, 0, 2),
                        ToolTip = "Unchecked: ignore · Checked: must have · Indeterminate: must not have",
                    };
                    cb.Checked += FilterChip_Toggled;
                    cb.Unchecked += FilterChip_Toggled;
                    cb.Indeterminate += FilterChip_Toggled;
                    FilterTagsPanel.Items.Add(cb);
                }
            }
            finally
            {
                _rebuildingFilters = false;
            }
        }

        private void FilterChip_Toggled(object sender, RoutedEventArgs e)
        {
            if (_rebuildingFilters) return;
            if (sender is not CheckBox cb || cb.Tag is not string tag) return;

            // false = ignore (not stored), true = include, null = exclude.
            if (cb.IsChecked == false)
                _tagFilterStates.Remove(tag);
            else
                _tagFilterStates[tag] = cb.IsChecked;

            ApplyFilters();
        }

        private APPEARANCE_TYPE SelectedKind() => KindTabs.SelectedIndex switch
        {
            1 => APPEARANCE_TYPE.AppearanceObject,
            2 => APPEARANCE_TYPE.AppearanceEffect,
            3 => APPEARANCE_TYPE.AppearanceMissile,
            _ => APPEARANCE_TYPE.AppearanceOutfit,
        };

        private void ApplyFilters()
        {
            var kind = SelectedKind();
            string search = (SearchBox?.Text ?? string.Empty).Trim().ToLowerInvariant();

            var includeTags = _tagFilterStates
                .Where(kv => kv.Value == true)
                .Select(kv => kv.Key)
                .ToList();
            var excludeTags = _tagFilterStates
                .Where(kv => kv.Value == null)
                .Select(kv => kv.Key)
                .ToList();

            _visibleItems.Clear();
            var batch = new List<CollectionItemVm>();
            foreach (var item in _allItems)
            {
                if (item.Entry.Kind != kind) continue;

                if (includeTags.Count > 0 &&
                    !includeTags.All(t => item.Entry.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)))
                    continue;

                if (excludeTags.Count > 0 &&
                    excludeTags.Any(t => item.Entry.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)))
                    continue;

                if (!string.IsNullOrEmpty(search) && !MatchesSearch(item, search))
                    continue;

                batch.Add(item);
            }

            // Newest additions first (same order as <see cref="BuildAllItems"/>; stable on ties).
            foreach (var item in batch
                         .OrderByDescending(x => x.Entry.DateAdded)
                         .ThenBy(x => x.Entry.Hash, StringComparer.OrdinalIgnoreCase))
                _visibleItems.Add(item);

            UpdateStatusLine();
        }

        private static bool MatchesSearch(CollectionItemVm item, string needle)
        {
            if (item.Entry.Appearance != null &&
                item.Entry.Appearance.Id.ToString().Contains(needle))
                return true;
            if (item.Entry.Hash.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return true;
            foreach (var tag in item.Entry.Tags)
                if (tag.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    return true;
            string dLocal = item.Entry.DateAdded.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string dUtc = item.Entry.DateAdded.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (dLocal.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                dUtc.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        private void UpdateStatusLine()
        {
            StatusLine.Text = _allItems.Count == 0
                ? "Collection is empty. Right-click an object in the editor list → Add to Collection."
                : $"Showing {_visibleItems.Count} of {_allItems.Count} entries. ({_store.Root})";
        }

        // ----------------------------------------------------------------------
        // UI events
        // ----------------------------------------------------------------------

        private void KindTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            ApplyFilters();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            ApplyFilters();
        }

        private void ClearFiltersButton_Click(object sender, RoutedEventArgs e)
        {
            _tagFilterStates.Clear();
            SearchBox.Text = string.Empty;
            RebuildFilterChips();
            ApplyFilters();
        }

        /// <summary>
        /// Pull fresh state from disk. Useful when another editor instance
        /// added, removed, or retagged entries while this window was open.
        /// Stops every running VM timer first so we don't leak animation
        /// callbacks across the reload, then rebuilds the grid and filter
        /// chips — previously-active tag filters are kept if the tag still
        /// exists after reload (see <see cref="RebuildFilterChips"/>).
        /// </summary>
        private void ReloadButton_Click(object sender, RoutedEventArgs e)
        {
            int before = _allItems.Count;

            StopAllAnimations();

            try
            {
                _store.Reload();
            }
            catch (Exception ex)
            {
                StatusLine.Text = $"Reload failed: {ex.Message}";
                return;
            }

            // The previous selection (if any) now points at stale VMs — the
            // new BuildAllItems() has fresh instances even for unchanged
            // hashes. Clear selection so the details pane resets.
            EntriesList.SelectedItems.Clear();

            BuildAllItems();
            RebuildFilterChips();
            ApplyFilters();
            PopulateDetailsFromSelection();

            int after = _allItems.Count;
            int delta = after - before;
            string deltaText = delta switch
            {
                > 0 => $" (+{delta} new)",
                < 0 => $" ({delta} removed)",
                _ => string.Empty,
            };
            StatusLine.Text = $"Reloaded. {after} entries total{deltaText}. ({_store.Root})";
        }

        private void EntriesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => PopulateDetailsFromSelection();

        private void EntriesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is not DependencyObject src) return;
            if (Utils.FindAncestorOrSelf<ListViewItem>(src)?.DataContext is not CollectionItemVm vm)
                return;
            ImportToProject(vm);
        }

        private List<CollectionItemVm> GetSelectedVms()
        {
            return EntriesList.SelectedItems.Cast<CollectionItemVm>().ToList();
        }

        // --- Drag source (drop onto DatEditor.ObjListView to replace) ---------

        private Point _dragStartPoint;
        private bool _dragActive;

        /// <summary>
        /// Selection as it was before the ListView processed this click. Used when
        /// Ctrl+click would toggle an item off on mouse-down but the user is
        /// starting a multi-row drag from that tile.
        /// </summary>
        private List<CollectionItemVm> _mouseDownMultiDragSnapshot;

        /// <summary>
        /// Extended selection clears to a single row on plain click. When several
        /// rows are selected and the user presses on one of those rows to drag,
        /// swallow the click so the multi-selection stays intact. Ctrl/Shift are
        /// not swallowed so a simple Ctrl+click can still toggle; dragging from
        /// such a cell restores <see cref="_mouseDownMultiDragSnapshot"/> once
        /// the drag threshold is crossed.
        /// </summary>
        private void EntriesList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStartPoint = e.GetPosition(null);
            _mouseDownMultiDragSnapshot = null;

            if (EntriesList.SelectedItems.Count <= 1)
                return;

            Point p = e.GetPosition(EntriesList);
            var result = VisualTreeHelper.HitTest(EntriesList, p);
            if (result == null)
                return;

            var listViewItem = Utils.FindAncestorOrSelf<ListViewItem>(result.VisualHit);
            if (listViewItem?.DataContext is not CollectionItemVm hit)
                return;

            if (!EntriesList.SelectedItems.Contains(hit))
                return;

            _mouseDownMultiDragSnapshot = GetSelectedVms();

            ModifierKeys mods = Keyboard.Modifiers;
            if ((mods & ModifierKeys.Control) == 0 && (mods & ModifierKeys.Shift) == 0)
                e.Handled = true;
        }

        private void EntriesList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
            => _mouseDownMultiDragSnapshot = null;

        /// <summary>
        /// Keep selected rows in list order when dragging more than one entry.
        /// </summary>
        private List<CollectionItemVm> BuildOrderedDragSet(CollectionItemVm vmUnderPointer, List<CollectionItemVm> selectedBasis)
        {
            if (selectedBasis.Count > 1 && selectedBasis.Contains(vmUnderPointer))
            {
                return selectedBasis
                    .Select(v => EntriesList.Items.IndexOf(v))
                    .Where(ix => ix >= 0)
                    .OrderBy(ix => ix)
                    .Select(ix => (CollectionItemVm)EntriesList.Items[ix])
                    .ToList();
            }

            if (selectedBasis.Count == 0 || !selectedBasis.Contains(vmUnderPointer))
            {
                EntriesList.SelectedItem = vmUnderPointer;
                return new List<CollectionItemVm> { vmUnderPointer };
            }

            return new List<CollectionItemVm> { vmUnderPointer };
        }

        private void EntriesList_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_dragActive || e.LeftButton != MouseButtonState.Pressed) return;

            Point now = e.GetPosition(null);
            if (Math.Abs(now.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(now.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            // Resolve the item under the pointer; if we're not on a grid cell
            // (e.g. whitespace between cells) this is a no-op so we don't start
            // a drag while the user is just scrolling.
            var hit = VisualTreeHelper.HitTest(EntriesList, e.GetPosition(EntriesList));
            if (hit == null) return;

            var item = Utils.FindAncestorOrSelf<ListViewItem>(hit.VisualHit);
            if (item?.DataContext is not CollectionItemVm vmUnderPointer) return;

            List<CollectionItemVm> selectedBasis;
            if (_mouseDownMultiDragSnapshot != null &&
                _mouseDownMultiDragSnapshot.Contains(vmUnderPointer))
            {
                selectedBasis = _mouseDownMultiDragSnapshot;
                EntriesList.SelectedItems.Clear();
                foreach (var v in selectedBasis)
                    EntriesList.SelectedItems.Add(v);
            }
            else
            {
                selectedBasis = GetSelectedVms();
            }

            List<CollectionItemVm> dragSet = BuildOrderedDragSet(vmUnderPointer, selectedBasis);

            _dragActive = true;
            try
            {
                var payload = new CollectionDragPayload
                {
                    SourceHashes = dragSet.Select(v => v.Entry.Hash).ToList(),
                    SourceMenuIndex = CollectionItemVm.KindToMenuIndex(dragSet[0].Entry.Kind),
                };
                var data = new DataObject();
                data.SetData(payload);

                // Clear any stale pending op from a previous drag so we don't
                // accidentally commit it if this drag is cancelled.
                _host.PendingCollectionReplace = null;

                DragDrop.DoDragDrop(EntriesList, data, DragDropEffects.Link);

                _host.ClearCollectionDropHighlight();

                var op = _host.PendingCollectionReplace;
                _host.PendingCollectionReplace = null;
                if (op?.SourceHashes == null || op.TargetAppearances == null) return;

                var dragHashes = dragSet.Select(v => v.Entry.Hash).ToList();
                int take = op.SourceHashes.Count;
                if (take > dragHashes.Count) return;
                if (!dragHashes.Take(take).SequenceEqual(op.SourceHashes, StringComparer.OrdinalIgnoreCase))
                    return;

                var sources = dragSet.Take(take).Select(v => v.Entry.Appearance).ToList();
                _host.ApplyCollectionReplace(op, sources);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Collection replacement failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _dragActive = false;
                _mouseDownMultiDragSnapshot = null;
            }
        }

        // ----------------------------------------------------------------------
        // Details pane (tag editor)
        // ----------------------------------------------------------------------

        private readonly List<string> _editingTags = new();

        private void PopulateDetailsFromSelection()
        {
            _editingTags.Clear();
            DetailsTagsPanel.Children.Clear();

            var selected = GetSelectedVms();
            int count = selected.Count;
            bool has = count > 0;
            SaveTagsButton.IsEnabled = has;
            RemoveEntryButton.IsEnabled = has;
            ImportToProjectButton.IsEnabled = has;
            DetailTagInput.IsEnabled = has;
            AddDetailTagButton.IsEnabled = has;

            if (!has)
            {
                PreviewImage.Source = null;
                DetailsSummaryText.Text = "Select one or more entries to view details.";
                RemoveEntryButton.Content = "Remove Entry";
                return;
            }

            RemoveEntryButton.Content = count > 1 ? "Remove Entries" : "Remove Entry";

            if (count == 1)
            {
                var entry = selected[0].Entry;
                PreviewImage.Source = selected[0].Image;
                string addedLocal = entry.DateAdded.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
                DetailsSummaryText.Text =
                    $"Kind: {CollectionItemVm.FormatKindLabel(entry.Kind)}" + Environment.NewLine +
                    $"Added: {addedLocal} (local)" + Environment.NewLine +
                    $"Hash: {(entry.Hash.Length >= 12 ? entry.Hash.Substring(0, 12) : entry.Hash)}…";

                _editingTags.AddRange(entry.Tags);
            }
            else
            {
                PreviewImage.Source = null;
                DetailsSummaryText.Text =
                    $"{count} entries selected." + Environment.NewLine +
                    "Tag edits apply to every selected entry.";

                var union = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var vm in selected)
                    foreach (var tag in vm.Entry.Tags)
                        union.Add(tag);
                _editingTags.AddRange(union.OrderBy(t => t, StringComparer.OrdinalIgnoreCase));
            }

            RebuildEditingTagChips();
        }

        private void DetailTagInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            CommitDetailTagInput();
        }

        private void AddDetailTagButton_Click(object sender, RoutedEventArgs e)
            => CommitDetailTagInput();

        private void CommitDetailTagInput()
        {
            if (!DetailTagInput.IsEnabled) return;

            string raw = DetailTagInput.Text;
            DetailTagInput.Clear();
            if (string.IsNullOrWhiteSpace(raw)) return;

            bool added = false;
            foreach (var piece in raw.Split(new[] { ',', ';', ' ', '\t' },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                string tag = piece.Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(tag)) continue;
                if (_editingTags.Contains(tag, StringComparer.OrdinalIgnoreCase)) continue;
                _editingTags.Add(tag);
                added = true;
            }

            if (added)
                RebuildEditingTagChips();

            DetailTagInput.Focus();
        }

        private void RebuildEditingTagChips()
        {
            DetailsTagsPanel.Children.Clear();
            foreach (var tag in _editingTags.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
                DetailsTagsPanel.Children.Add(BuildRemovableChip(tag));
        }

        private Border BuildRemovableChip(string tag)
        {
            // Lightweight "chip" — a bordered pill with a text label and an X
            // button that pops the tag out of the editing list. Keeps the
            // styling dependency-free so it renders the same in every theme.
            var border = new Border
            {
                BorderThickness = new Thickness(1),
                BorderBrush = TryFindResource("MaterialDesignDivider") as System.Windows.Media.Brush
                              ?? System.Windows.Media.Brushes.Gray,
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(8, 2, 4, 2),
            };
            var stack = new StackPanel { Orientation = Orientation.Horizontal };
            stack.Children.Add(new TextBlock
            {
                Text = tag,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
            });
            var btn = new Button
            {
                Content = "\u00D7",
                Width = 20,
                Height = 20,
                Padding = new Thickness(0),
                ToolTip = "Remove tag",
            };
            if (TryFindResource("MaterialDesignFlatButton") is Style flat) btn.Style = flat;
            btn.Click += (_, _) =>
            {
                _editingTags.Remove(tag);
                RebuildEditingTagChips();
            };
            stack.Children.Add(btn);
            border.Child = stack;
            return border;
        }

        private void SaveTagsButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = GetSelectedVms();
            if (selected.Count == 0) return;

            var hashes = selected.Select(vm => vm.Entry.Hash).ToList();
            if (_store.ReplaceTagsForAll(hashes, _editingTags) == 0) return;

            foreach (var vm in selected)
                vm.RefreshTagsSummary();

            RebuildFilterChips();
            UpdateStatusLine();
        }

        private void RemoveEntryButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = GetSelectedVms();
            if (selected.Count == 0) return;

            var hashes = selected.Select(vm => vm.Entry.Hash).ToList();
            if (_store.RemoveEntries(hashes) == 0) return;

            foreach (var vm in selected)
            {
                _allItems.Remove(vm);
                _visibleItems.Remove(vm);
            }

            EntriesList.SelectedItems.Clear();
            RebuildFilterChips();
            ApplyFilters();
            PopulateDetailsFromSelection();
        }

        // ----------------------------------------------------------------------
        // Import into the active project
        // ----------------------------------------------------------------------

        private void ImportToProjectButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var vm in GetSelectedVms())
                ImportToProject(vm);
        }

        private void ImportToProject(CollectionItemVm item)
        {
            if (_host == null || !_host.IsModern)
            {
                MessageBox.Show(this,
                    "Collection import needs a modern assets client.",
                    "Import", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Import mutates the passed Appearances (re-ids, strips SpriteData,
            // sheet-packs, etc.), so hand it a deep clone rather than the canonical
            // in-collection entry.
            var package = new Appearances();
            var clone = item.Entry.Appearance.Clone();
            switch (item.Entry.Kind)
            {
                case APPEARANCE_TYPE.AppearanceOutfit: package.Outfit.Add(clone); break;
                case APPEARANCE_TYPE.AppearanceObject: package.Object.Add(clone); break;
                case APPEARANCE_TYPE.AppearanceEffect: package.Effect.Add(clone); break;
                case APPEARANCE_TYPE.AppearanceMissile: package.Missile.Add(clone); break;
                default: return;
            }

            try
            {
                _host.ImportCollectionPackage(package);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    $"Import failed: {ex.Message}",
                    "Import", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    }

    /// <summary>
    /// Grid-item view-model. Derives from <see cref="ShowList"/> so the base
    /// class's timer-driven <c>Image</c>/<c>Images</c> animation drives the
    /// grid thumbnail for free — we just need to populate
    /// <see cref="ShowList.Images"/> from the entry's embedded
    /// <c>SpriteData</c> using the same sprite-index math the main object
    /// list uses.
    /// </summary>
    public sealed class CollectionItemVm : ShowList
    {
        public CollectionEntry Entry { get; }

        public string DisplayId { get; }

        private string _tagsSummary;
        public string TagsSummary
        {
            get => _tagsSummary;
            private set
            {
                if (_tagsSummary == value) return;
                _tagsSummary = value;
                NotifyPropertyChanged(nameof(TagsSummary));
            }
        }

        public CollectionItemVm(CollectionEntry entry)
        {
            Entry = entry;
            Id = entry.Appearance?.Id ?? 0;
            DisplayId = entry.Appearance?.Id.ToString() ?? "?";
            RefreshTagsSummary();

            var frames = BuildAnimationFrames(entry);
            if (frames.Count > 0)
            {
                Images = frames.Cast<ImageSource>().ToList();
                StartAnimation();
            }
        }

        public void RefreshTagsSummary()
        {
            TagsSummary = Entry.Tags.Count == 0
                ? "(no tags)"
                : string.Join(", ", Entry.Tags);
        }

        /// <summary>Same labels as the kind tabs (Outfit / Object / Effect / Missile).</summary>
        public static string FormatKindLabel(APPEARANCE_TYPE kind) => kind switch
        {
            APPEARANCE_TYPE.AppearanceOutfit => "Outfit",
            APPEARANCE_TYPE.AppearanceObject => "Object",
            APPEARANCE_TYPE.AppearanceEffect => "Effect",
            APPEARANCE_TYPE.AppearanceMissile => "Missile",
            _ => kind.ToString(),
        };

        /// <summary>
        /// Walk the first frame group's animation phases, keeping the same
        /// (patternX, patternY) cell the main object list picks for the given
        /// kind, and decode the PNG bytes stored inline in
        /// <see cref="Appearance.SpriteData"/>. After
        /// collection serialize, <c>SpriteId[i]</c> is
        /// a direct 0-based index into <c>SpriteData</c> so no profile-specific
        /// lookup is needed.
        /// </summary>
        private static List<BitmapImage> BuildAnimationFrames(CollectionEntry entry)
        {
            var frames = new List<BitmapImage>();
            var appearance = entry.Appearance;
            if (appearance == null || appearance.FrameGroup.Count == 0)
                return frames;

            var fg0 = appearance.FrameGroup[0];
            var spriteInfo = fg0.SpriteInfo;
            if (spriteInfo?.SpriteId == null || spriteInfo.SpriteId.Count == 0)
                return frames;

            int menuIdx = KindToMenuIndex(entry.Kind);
            int phaseCount = spriteInfo.Animation != null
                ? spriteInfo.Animation.SpritePhase.Count
                : 1;
            if (phaseCount < 1) phaseCount = 1;

            int patternX = (menuIdx == 0 || menuIdx == 2)
                ? (int)Math.Min(2, spriteInfo.PatternWidth - 1)
                : 0;
            int patternY = menuIdx == 2
                ? (int)Math.Min(1, spriteInfo.PatternHeight - 1)
                : 0;
            if (patternX < 0) patternX = 0;
            if (patternY < 0) patternY = 0;

            for (int phase = 0; phase < phaseCount; phase++)
            {
                int flatIndex = ComputeSpriteIndex(spriteInfo, 0, patternX, patternY, 0, phase);
                if (flatIndex < 0 || flatIndex >= spriteInfo.SpriteId.Count) continue;

                int dataIndex = (int)spriteInfo.SpriteId[flatIndex];
                if (dataIndex < 0 || dataIndex >= appearance.SpriteData.Count) continue;

                var bitmap = DecodeSprite(appearance.SpriteData[dataIndex].ToByteArray());
                if (bitmap != null) frames.Add(bitmap);
            }

            return frames;
        }

        private static int ComputeSpriteIndex(SpriteInfo info, int layer, int patternX, int patternY, int patternZ, int phase)
        {
            int index = 0;
            if (info.Animation != null && info.Animation.SpritePhase.Count > 0)
                index = phase % info.Animation.SpritePhase.Count;
            index = index * (int)info.PatternDepth + patternZ;
            index = index * (int)info.PatternHeight + patternY;
            index = index * (int)info.PatternWidth + patternX;
            index = index * (int)info.Layers + layer;
            return index;
        }

        public static int KindToMenuIndex(APPEARANCE_TYPE kind) => kind switch
        {
            APPEARANCE_TYPE.AppearanceObject => 1,
            APPEARANCE_TYPE.AppearanceEffect => 2,
            APPEARANCE_TYPE.AppearanceMissile => 3,
            _ => 0,
        };

        private static BitmapImage DecodeSprite(byte[] bytes)
        {
            try
            {
                using var stream = new MemoryStream(bytes);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                return null;
            }
        }
    }
}
