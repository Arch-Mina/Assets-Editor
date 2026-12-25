using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace Assets_Editor
{
    public partial class SpriteStudioWindow : Window
    {
        private readonly SpriteStudioViewModel _viewModel;
        private int _canvasCounter;
        private Point _paletteDragStartPoint;
        private SpritePaletteItem _paletteDragItem;
        private ListView _paletteDragListView;

        public SpriteStudioWindow(DatEditor host)
        {
            InitializeComponent();
            _viewModel = new SpriteStudioViewModel(host);
            ObjectBuilder.SetHost(host);
            DataContext = _viewModel;
            _viewModel.ProjectSpriteNavigateRequested += OnProjectSpriteNavigateRequested;
            Loaded += SpriteStudioWindow_Loaded;
            Closed += (_, _) => _viewModel.ProjectSpriteNavigateRequested -= OnProjectSpriteNavigateRequested;
        }

        internal bool HasUnsavedWork =>
            WorkspaceTabs.Items.OfType<TabItem>().Any(tab => tab.Content is SpriteCanvasEditor canvas && canvas.HasUnsavedCanvas);

        internal bool ImportUnsavedCanvasWork()
        {
            foreach (var canvas in WorkspaceTabs.Items.OfType<TabItem>().Select(tab => tab.Content).OfType<SpriteCanvasEditor>())
            {
                var images = canvas.GetUnsavedSpriteImages();
                if (images.Count == 0)
                    continue;

                try
                {
                    var results = _viewModel.Repository.AddSprites(images.ToList());
                    if (results.Count == 0 || results.Any(result => !result.Success))
                    {
                        _viewModel.StatusMessage = results.LastOrDefault()?.Message ?? "Canvas import failed.";
                        return false;
                    }
                    canvas.MarkSpritesImported(images);
                }
                catch (Exception ex)
                {
                    _viewModel.StatusMessage = $"Canvas import failed: {ex.Message}";
                    return false;
                }
            }

            _viewModel.LoadProjectSprites();
            return true;
        }

        internal void ReloadProjectSprites() => _viewModel.LoadProjectSprites();

        private void OnProjectSpriteNavigateRequested(SpritePaletteItem item)
        {
            if (item == null || ProjectSpritesList == null)
                return;

            ProjectSpritesList.SelectedItem = item;
            _viewModel.QueueProjectThumbnail(item);
            // Virtualizing wrap panel may need a layout pass before ScrollIntoView sticks.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ProjectSpritesList.Items.Contains(item))
                    ProjectSpritesList.ScrollIntoView(item);
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void SpriteStudioWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= SpriteStudioWindow_Loaded;
            Dispatcher.BeginInvoke(new System.Action(_viewModel.LoadProjectSprites), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void LoadExternalFilesButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "Image Files|*.png;*.bmp;*.jpg;*.jpeg|All Files|*.*",
                Multiselect = true,
            };

            if (dialog.ShowDialog(this) != true)
                return;

            foreach (string fileName in dialog.FileNames)
                _viewModel.AddExternalFile(fileName);

            _viewModel.StatusMessage = $"Loaded {dialog.FileNames.Length} external sprites.";
        }

        private void LoadExternalFolderButton_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new Forms.FolderBrowserDialog
            {
                Description = "Choose a folder of external sprite images",
                UseDescriptionForTitle = true,
            };

            if (dialog.ShowDialog() == Forms.DialogResult.OK)
                _viewModel.AddExternalFolder(dialog.SelectedPath);
        }

        private void LoadExternalSheetButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "Image Files|*.png;*.bmp;*.jpg;*.jpeg|All Files|*.*",
                Multiselect = false,
                Title = $"Choose a sprite sheet to slice into {_viewModel.ExternalSheetTileWidth}x{_viewModel.ExternalSheetTileHeight} tiles",
            };

            if (dialog.ShowDialog(this) != true)
                return;

            int added = _viewModel.AddExternalSheetFile(dialog.FileName, _viewModel.ExternalSheetTileWidth, _viewModel.ExternalSheetTileHeight);
            if (added == 0)
                _viewModel.StatusMessage = "No tiles were loaded from the selected sheet.";
        }

        private void ImportSelectedExternalButton_Click(object sender, RoutedEventArgs e)
        {
            var selectedItems = ExternalSpritesList.SelectedItems
                .OfType<SpritePaletteItem>()
                .Where(item => item.Image is BitmapSource)
                .ToList();

            if (selectedItems.Count == 0)
            {
                _viewModel.StatusMessage = "Select one or more external sprites to import.";
                return;
            }

            try
            {
                var results = _viewModel.Repository.AddSprites(selectedItems.Select(item => (BitmapSource)item.Image).ToList());
                int imported = results.Count(result => result.Success);
                string lastMessage = results.LastOrDefault()?.Message;

                _viewModel.LoadProjectSprites();
                _viewModel.StatusMessage = imported > 0
                    ? $"Imported {imported} external sprite(s) into the project."
                    : lastMessage ?? "No external sprites were imported.";
            }
            catch (Exception ex)
            {
                _viewModel.StatusMessage = $"Import failed: {ex.Message}";
            }
        }

        private void RemoveSelectedExternalButton_Click(object sender, RoutedEventArgs e)
        {
            var selectedItems = ExternalSpritesList.SelectedItems
                .OfType<SpritePaletteItem>()
                .ToList();

            if (selectedItems.Count == 0)
            {
                _viewModel.StatusMessage = "Select one or more external sprites to remove.";
                return;
            }

            _viewModel.RemoveExternalSprites(selectedItems);
        }

        private void ClearExternalLibraryButton_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.ExternalSprites.Count == 0)
            {
                _viewModel.StatusMessage = "External library is already empty.";
                return;
            }

            var confirm = MessageBox.Show(
                this,
                "Clear all external library sprites?\n\nThis only removes them from the temporary palette.",
                "Clear External Library",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == MessageBoxResult.Yes)
                _viewModel.ClearExternalSprites();
        }

        private void ClearSelectedProjectSpritesButton_Click(object sender, RoutedEventArgs e)
        {
            var selectedItems = ProjectSpritesList.SelectedItems
                .OfType<SpritePaletteItem>()
                .Where(item => item.ProjectSpriteId.HasValue)
                .ToList();

            if (selectedItems.Count == 0)
            {
                _viewModel.StatusMessage = "Select one or more project sprites to clear.";
                return;
            }

            var clearItems = selectedItems;
            bool legacy = !_viewModel.Host.IsModern;
            string expl = legacy
                ? "In legacy .spr mode: selected ids are set to a transparent image (same ids, empty pixels).\n\n"
                : "Object / appearance references will keep the same sprite ids; pixels become transparent where cleared.\n\n";
            var confirm = MessageBox.Show(
                this,
                $"Clear {clearItems.Count} selected sprite(s)?\n\n{expl}Continue?",
                "Clear Project Sprites",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
                return;

            int clearCount = 0;
            string lastMessage = null;
            using (_viewModel.Host.BeginProjectEdit("clear sprites", objects: false))
            {
                foreach (SpritePaletteItem item in clearItems)
                {
                    SpriteEditResult result = _viewModel.Repository.DeleteSprite(item.ProjectSpriteId.Value);
                    lastMessage = result.Message;
                    if (result.Success)
                        clearCount++;
                }
            }

            _viewModel.LoadProjectSprites();
            _viewModel.StatusMessage = clearCount > 0
                ? $"Cleared {clearCount} project sprite(s) to transparent (same ids)."
                : lastMessage ?? "No project sprites were cleared.";
        }

        private void ExportSelectedProjectSpritesButton_Click(object sender, RoutedEventArgs e)
        {
            var selectedItems = ProjectSpritesList.SelectedItems
                .OfType<SpritePaletteItem>()
                .Where(item => item.ProjectSpriteId.HasValue)
                .ToList();

            if (selectedItems.Count == 0)
            {
                _viewModel.StatusMessage = "Select one or more project sprites to export.";
                return;
            }

            if (selectedItems.Count == 1)
            {
                SpritePaletteItem item = selectedItems[0];
                var dialog = new SaveFileDialog
                {
                    Filter = "PNG Files (*.png)|*.png",
                    DefaultExt = "png",
                    FileName = $"sprite_{item.ProjectSpriteId}.png",
                };

                if (dialog.ShowDialog(this) == true && ExportProjectSprite(item, dialog.FileName))
                    _viewModel.StatusMessage = $"Exported sprite {item.ProjectSpriteId}.";

                return;
            }

            using var folderDialog = new Forms.FolderBrowserDialog
            {
                Description = "Choose a folder to export selected project sprites",
                UseDescriptionForTitle = true,
            };

            if (folderDialog.ShowDialog() != Forms.DialogResult.OK)
                return;

            int exported = 0;
            foreach (SpritePaletteItem item in selectedItems)
            {
                string filePath = Path.Combine(folderDialog.SelectedPath, $"sprite_{item.ProjectSpriteId}.png");
                if (ExportProjectSprite(item, filePath))
                    exported++;
            }

            _viewModel.StatusMessage = $"Exported {exported} project sprite(s).";
        }

        private void ReplaceSelectedProjectSpritesButton_Click(object sender, RoutedEventArgs e)
        {
            var targets = ProjectSpritesList.SelectedItems
                .OfType<SpritePaletteItem>()
                .Where(item => item.ProjectSpriteId.HasValue)
                .ToList();

            var sources = ExternalSpritesList.SelectedItems
                .OfType<SpritePaletteItem>()
                .Where(item => item.Image is BitmapSource)
                .ToList();

            if (targets.Count == 0)
            {
                _viewModel.StatusMessage = "Select one or more project sprites to replace.";
                return;
            }

            if (sources.Count == 0)
            {
                _viewModel.StatusMessage = "Select one or more external sprites as replacement sources.";
                return;
            }

            if (sources.Count != 1 && sources.Count != targets.Count)
            {
                _viewModel.StatusMessage = "Select one external sprite for all targets, or match source and target counts.";
                return;
            }

            var confirm = MessageBox.Show(
                this,
                $"Replace {targets.Count} project sprite(s) from selected external sprite(s)?",
                "Replace Project Sprites",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes)
                return;

            int replaced = 0;
            string lastMessage = null;
            using (_viewModel.Host.BeginProjectEdit("replace sprites", objects: false))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    SpritePaletteItem target = targets[i];
                    SpritePaletteItem source = sources.Count == 1 ? sources[0] : sources[i];
                    SpriteEditResult result = _viewModel.Repository.ReplaceSprite(target.ProjectSpriteId.Value, (BitmapSource)source.Image);
                    lastMessage = result.Message;
                    if (result.Success)
                        replaced++;
                }
            }

            _viewModel.LoadProjectSprites();
            _viewModel.StatusMessage = replaced > 0
                ? $"Replaced {replaced} project sprite(s)."
                : lastMessage ?? "No project sprites were replaced.";
        }

        private void ProjectSpritesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            foreach (SpritePaletteItem item in e.AddedItems.OfType<SpritePaletteItem>())
                _viewModel.QueueProjectThumbnail(item);
        }

        private void PaletteItem_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: SpritePaletteItem item })
                _viewModel.QueueProjectThumbnail(item);
        }

        private void PaletteList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            ResetPaletteDragState();

            if (sender is not ListView listView)
                return;

            if (FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject)?.DataContext is not SpritePaletteItem item)
                return;

            _paletteDragStartPoint = e.GetPosition(listView);
            _paletteDragItem = item;
            _paletteDragListView = listView;
        }

        private void PaletteList_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed ||
                sender is not ListView listView ||
                !ReferenceEquals(listView, _paletteDragListView) ||
                _paletteDragItem == null)
                return;

            Point currentPosition = e.GetPosition(listView);
            Vector movement = currentPosition - _paletteDragStartPoint;
            if (Math.Abs(movement.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(movement.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            SpriteDragData dragData = _viewModel.CreateDragData(_paletteDragItem);
            if (dragData?.Image == null)
            {
                ResetPaletteDragState();
                return;
            }

            var dataObject = new DataObject();
            dataObject.SetData(SpriteStudioDragDrop.DataFormat, dragData);
            DragDrop.DoDragDrop(listView, dataObject, DragDropEffects.Copy);
            ResetPaletteDragState();
        }

        private void PaletteList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => ResetPaletteDragState();

        private void ResetPaletteDragState()
        {
            _paletteDragItem = null;
            _paletteDragListView = null;
        }

        private void WorkspaceTabs_PreviewDragOver(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat))
                return;

            if (FindAncestor<TabItem>(e.OriginalSource as DependencyObject) is TabItem hoveredTab &&
                !ReferenceEquals(WorkspaceTabs.SelectedItem, hoveredTab))
            {
                WorkspaceTabs.SelectedItem = hoveredTab;
            }
        }

        private void Workspace_DragEnter(object sender, DragEventArgs e) => ApplyWorkspaceDragEffect(e);

        private void Workspace_DragOver(object sender, DragEventArgs e) => ApplyWorkspaceDragEffect(e);

        private void Workspace_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat))
                return;

            if (e.Data.GetData(SpriteStudioDragDrop.DataFormat) is SpriteDragData sprite)
            {
                AddSpriteToSelectedWorkspace(sprite);
                e.Handled = true;
            }
        }

        private void ProjectSpriteItem_DragEnter(object sender, DragEventArgs e) => ApplyProjectSpriteDragEffect(sender, e);

        private void ProjectSpriteItem_DragOver(object sender, DragEventArgs e) => ApplyProjectSpriteDragEffect(sender, e);

        private void ProjectSpriteItem_Drop(object sender, DragEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: SpritePaletteItem target } ||
                target.SourceKind != SpriteSourceKind.ProjectSprite ||
                target.ProjectSpriteId == null ||
                !e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat) ||
                e.Data.GetData(SpriteStudioDragDrop.DataFormat) is not SpriteDragData source ||
                source.Image == null)
            {
                return;
            }

            if (source.SourceKind == SpriteSourceKind.ProjectSprite &&
                source.ProjectSpriteId == target.ProjectSpriteId)
            {
                return;
            }

            SpriteEditResult result = _viewModel.Repository.ReplaceSprite(target.ProjectSpriteId.Value, source.Image);
            _viewModel.StatusMessage = result.Message;

            if (result.Success)
                target.Image = _viewModel.Repository.GetSprite(target.ProjectSpriteId.Value);

            e.Handled = true;
        }

        private void NewCanvasButton_Click(object sender, RoutedEventArgs e)
        {
            GetOrCreateCanvasTab(forceNew: true);
        }

        private void ImportSelectedCanvasButton_Click(object sender, RoutedEventArgs e)
        {
            if (WorkspaceTabs.SelectedItem is not TabItem { Content: SpriteCanvasEditor canvas })
            {
                _viewModel.StatusMessage = "Select a canvas tab first.";
                return;
            }

            var selectedImages = canvas.GetSelectedSpriteImages();
            if (selectedImages.Count == 0)
            {
                _viewModel.StatusMessage = "Select one or more canvas sprites to import.";
                return;
            }

            try
            {
                var results = _viewModel.Repository.AddSprites(selectedImages.ToList());
                int imported = results.Count(result => result.Success);
                string lastMessage = results.LastOrDefault()?.Message;
                if (imported > 0)
                    canvas.MarkSpritesImported(selectedImages);

                _viewModel.LoadProjectSprites();
                _viewModel.StatusMessage = imported > 0
                    ? $"Imported {imported} canvas sprite(s) into the project."
                    : lastMessage ?? "No canvas sprites were imported.";
            }
            catch (Exception ex)
            {
                _viewModel.StatusMessage = $"Import failed: {ex.Message}";
            }
        }

        private void NewSheetButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_viewModel.Host.IsModern)
            {
                _viewModel.StatusMessage = "Sprite sheets are available on modern clients.";
                return;
            }

            var sheetEditor = new SpriteSheetEditorControl(_viewModel);
            AddWorkspaceTab("Sheet Editor", sheetEditor);
        }

        private void ObjectBuilderButton_Click(object sender, RoutedEventArgs e)
        {
            bool show = ObjectBuilderPanel.Visibility != Visibility.Visible;
            ObjectBuilderPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            ObjectBuilderSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            ObjectBuilderSplitterRow.Height = show ? new GridLength(5) : new GridLength(0);
            ObjectBuilderRow.Height = show ? new GridLength(380) : new GridLength(0);
        }

        private SpriteCanvasEditor GetOrCreateCanvasTab(bool forceNew = false)
        {
            if (!forceNew && WorkspaceTabs.SelectedItem is TabItem { Content: SpriteCanvasEditor selectedCanvas })
                return selectedCanvas;

            foreach (TabItem tab in WorkspaceTabs.Items.OfType<TabItem>())
            {
                if (!forceNew && tab.Content is SpriteCanvasEditor existingCanvas)
                {
                    WorkspaceTabs.SelectedItem = tab;
                    return existingCanvas;
                }
            }

            var canvas = new SpriteCanvasEditor();
            AddWorkspaceTab($"Canvas {++_canvasCounter}", canvas);
            return canvas;
        }

        private TabItem AddWorkspaceTab(string title, object content)
        {
            var tabItem = new TabItem
            {
                Header = CreateTabHeader(title),
                Content = content,
            };

            if (WorkspaceTabs.Items.Contains(WelcomeTab))
                WorkspaceTabs.Items.Remove(WelcomeTab);

            WorkspaceTabs.Items.Add(tabItem);
            WorkspaceTabs.SelectedItem = tabItem;
            return tabItem;
        }

        private FrameworkElement CreateTabHeader(string title)
        {
            var panel = new DockPanel { LastChildFill = false };
            var text = new TextBlock
            {
                Text = title,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };
            var closeButton = new Button
            {
                Content = "x",
                Padding = new Thickness(4, 0, 4, 0),
                MinWidth = 20,
                Height = 20,
                Tag = title,
            };
            closeButton.Click += CloseWorkspaceTab_Click;

            DockPanel.SetDock(closeButton, Dock.Right);
            panel.Children.Add(text);
            panel.Children.Add(closeButton);
            return panel;
        }

        private void CloseWorkspaceTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button)
                return;

            TabItem tab = WorkspaceTabs.Items
                .OfType<TabItem>()
                .FirstOrDefault(item => IsDescendantOf(button, item));

            if (tab == null)
                return;

            WorkspaceTabs.Items.Remove(tab);
            if (WorkspaceTabs.Items.Count == 0)
                WorkspaceTabs.Items.Add(WelcomeTab);
        }

        private static bool IsDescendantOf(DependencyObject child, DependencyObject parent)
        {
            DependencyObject current = child;
            while (current != null)
            {
                if (ReferenceEquals(current, parent))
                    return true;

                current = System.Windows.Media.VisualTreeHelper.GetParent(current);
            }

            return false;
        }

        private static T FindAncestor<T>(DependencyObject child) where T : DependencyObject
        {
            DependencyObject current = child;
            while (current != null)
            {
                if (current is T match)
                    return match;

                current = System.Windows.Media.VisualTreeHelper.GetParent(current);
            }

            return null;
        }

        private void AddSpriteToCanvas(SpriteCanvasEditor canvas, SpriteDragData sprite)
        {
            if (canvas == null || sprite?.Image is not BitmapSource image)
                return;

            string name = !string.IsNullOrWhiteSpace(sprite.SourcePath)
                ? sprite.SourcePath
                : sprite.DisplayName ?? sprite.ProjectSpriteId?.ToString();

            canvas.AddSpriteToCanvas(image, new Point(0, 0), name);

            string source = sprite.ProjectSpriteId.HasValue
                ? $"project sprite {sprite.ProjectSpriteId}"
                : sprite.DisplayName;
            _viewModel.StatusMessage = $"Added {source} to canvas.";
        }

        private void AddSpriteToSelectedWorkspace(SpriteDragData sprite)
        {
            SpriteCanvasEditor canvas = WorkspaceTabs.SelectedItem is TabItem { Content: SpriteCanvasEditor selectedCanvas }
                ? selectedCanvas
                : GetOrCreateCanvasTab();

            AddSpriteToCanvas(canvas, sprite);
        }

        private static string GetSpriteSourceLabel(SpriteDragData sprite)
        {
            if (sprite == null)
                return "sprite";

            if (sprite.ProjectSpriteId.HasValue)
                return $"project sprite {sprite.ProjectSpriteId}";

            return string.IsNullOrWhiteSpace(sprite.DisplayName) ? "sprite" : sprite.DisplayName;
        }

        private bool ExportProjectSprite(SpritePaletteItem item, string filePath)
        {
            if (item?.ProjectSpriteId == null)
                return false;

            BitmapSource image = _viewModel.Repository.GetSprite(item.ProjectSpriteId.Value);
            if (image == null)
            {
                _viewModel.StatusMessage = $"Sprite {item.ProjectSpriteId} could not be loaded.";
                return false;
            }

            using var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(stream);
            return true;
        }

        private void ApplyWorkspaceDragEffect(DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void ApplyProjectSpriteDragEffect(object sender, DragEventArgs e)
        {
            bool canReplace = sender is FrameworkElement { DataContext: SpritePaletteItem target } &&
                target.SourceKind == SpriteSourceKind.ProjectSprite &&
                e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat);

            e.Effects = canReplace ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
    }
}
