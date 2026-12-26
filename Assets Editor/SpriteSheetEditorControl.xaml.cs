using Microsoft.Win32;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Assets_Editor.Editor.Helpers;

namespace Assets_Editor
{
    public partial class SpriteSheetEditorControl : UserControl
    {
        private readonly SpriteStudioViewModel _viewModel;
        private SpriteSheetInfo _currentSheet;

        public static readonly DependencyProperty SheetColumnsProperty = DependencyProperty.Register(
            nameof(SheetColumns),
            typeof(int),
            typeof(SpriteSheetEditorControl),
            new PropertyMetadata(1));
        public static readonly DependencyProperty SheetZoomProperty = DependencyProperty.Register(
            nameof(SheetZoom),
            typeof(double),
            typeof(SpriteSheetEditorControl),
            new PropertyMetadata(1.0));

        public SpriteSheetEditorControl(SpriteStudioViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            SheetTileSizes = new ObservableCollection<SheetTileSizeOption>(
                ModernSheetSpriteType.OrderedTileSizes.Select(size => new SheetTileSizeOption(size.w, size.h)));
            DataContext = this;
            LoadSheets();
        }

        public ObservableCollection<SpriteSheetTileItem> Tiles { get; } = new();

        public ObservableCollection<SheetTileSizeOption> SheetTileSizes { get; }

        public int SheetColumns
        {
            get => (int)GetValue(SheetColumnsProperty);
            set => SetValue(SheetColumnsProperty, value);
        }

        public double SheetZoom
        {
            get => (double)GetValue(SheetZoomProperty);
            set => SetValue(SheetZoomProperty, value);
        }

        private void LoadSheets()
        {
            var sheets = _viewModel.Repository.GetSheets();
            SheetSelector.ItemsSource = sheets;
            SheetSelector.IsEnabled = sheets.Count > 0;

            if (sheets.Count > 0)
                SheetSelector.SelectedIndex = 0;
            else
                SheetInfoText.Text = "No project sprite sheets are available for this profile.";
        }

        private void SelectSheetContainingSprite(uint spriteId)
        {
            var sheets = _viewModel.Repository.GetSheets();
            SheetSelector.ItemsSource = sheets;
            SheetSelector.IsEnabled = sheets.Count > 0;

            SpriteSheetInfo sheet = sheets.FirstOrDefault(candidate =>
                spriteId >= candidate.FirstSpriteId &&
                spriteId <= candidate.LastSpriteId);

            if (sheet == null)
            {
                _viewModel.StatusMessage = $"No sheet contains sprite {spriteId}.";
                return;
            }

            SheetSelector.SelectedItem = sheet;
            LoadSheet(sheet);

            SpriteSheetTileItem tile = Tiles.FirstOrDefault(item => item.SpriteId == spriteId);
            if (tile != null)
            {
                TilesList.SelectedItem = tile;
                TilesList.ScrollIntoView(tile);
            }

            _viewModel.StatusMessage = $"Found sprite {spriteId} in {sheet.Name}.";
        }

        private void SheetSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SheetSelector.SelectedItem is not SpriteSheetInfo sheet)
                return;

            _currentSheet = sheet;
            LoadSheet(sheet);
        }

        private void LoadSheet(SpriteSheetInfo sheetInfo)
        {
            Tiles.Clear();
            if (sheetInfo.TileWidth <= 0 || sheetInfo.TileHeight <= 0)
            {
                _viewModel.StatusMessage = "The selected sheet has an unsupported tile size.";
                return;
            }

            SpriteSheet sheet = _viewModel.Repository.LoadSheet(sheetInfo);
            SheetColumns = ModernSheetSpriteType.AtlasPixelSize / sheetInfo.TileWidth;

            for (int i = 0; i < sheet.Tiles.Count; i++)
            {
                Tiles.Add(new SpriteSheetTileItem
                {
                    SpriteId = (uint)(sheetInfo.FirstSpriteId + i),
                    Index = i,
                    TileWidth = sheetInfo.TileWidth,
                    TileHeight = sheetInfo.TileHeight,
                    Image = sheet.Tiles[i],
                });
            }

            SheetInfoText.Text = $"{sheetInfo.FirstSpriteId}-{sheetInfo.LastSpriteId} | {sheetInfo.TileWidth}x{sheetInfo.TileHeight}";
            ApplyTilesListViewportSize(sheetInfo);
        }

        /// <summary>Sets <see cref="TilesList"/> size to <c>columns × tile</c> so <see cref="UniformGrid"/> rows are not stretched to a fixed 384px height.</summary>
        private void ApplyTilesListViewportSize(SpriteSheetInfo sheetInfo)
        {
            int tw = sheetInfo.TileWidth > 0 ? sheetInfo.TileWidth : 1;
            int th = sheetInfo.TileHeight > 0 ? sheetInfo.TileHeight : 1;
            int columns = Math.Max(1, SheetColumns);
            int count = Tiles.Count;
            int rows = count > 0 ? (count + columns - 1) / columns : 0;

            TilesList.Width = columns * tw;
            TilesList.Height = rows * th;
            TilesList.MaxWidth = double.PositiveInfinity;
            TilesList.MaxHeight = double.PositiveInfinity;
        }

        private void Tile_DragEnter(object sender, DragEventArgs e) => ApplyTileDragEffect(sender, e);

        private void Tile_DragOver(object sender, DragEventArgs e) => ApplyTileDragEffect(sender, e);

        private void Tile_Drop(object sender, DragEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: SpriteSheetTileItem tile } ||
                !e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat) ||
                e.Data.GetData(SpriteStudioDragDrop.DataFormat) is not SpriteDragData source ||
                source.Image is not BitmapSource image)
            {
                return;
            }

            SpriteEditResult result = _viewModel.Repository.ReplaceSprite(tile.SpriteId, image);
            _viewModel.StatusMessage = result.Message;

            if (result.Success)
            {
                tile.Image = _viewModel.Repository.GetSprite(tile.SpriteId);
                _viewModel.LoadProjectSprites();
                if (_currentSheet != null)
                    LoadSheet(_currentSheet);
            }

            e.Handled = true;
        }

        private void ExportSheetButton_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSheet == null || Tiles.Count == 0)
            {
                _viewModel.StatusMessage = "Select a sheet to export.";
                return;
            }

            var dialog = new SaveFileDialog
            {
                Filter = "PNG Files (*.png)|*.png",
                DefaultExt = "png",
                FileName = $"{SanitizeFileName(_currentSheet.Name)}.png",
            };

            Window owner = Window.GetWindow(this);
            bool? accepted = owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
            if (accepted != true)
                return;

            BitmapSource sheetImage = ComposeSheetBitmap();
            using var stream = new FileStream(dialog.FileName, FileMode.Create, FileAccess.Write);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(sheetImage));
            encoder.Save(stream);

            _viewModel.StatusMessage = $"Exported sheet {_currentSheet.Name}.";
        }

        private void CreateSheetButton_Click(object sender, RoutedEventArgs e)
        {
            if (NewSheetSizeSelector.SelectedItem is not SheetTileSizeOption size)
            {
                _viewModel.StatusMessage = "Choose a tile size for the new sheet.";
                return;
            }

            SpriteEditResult result = _viewModel.Repository.CreateSheet(size.Width, size.Height);
            _viewModel.StatusMessage = result.Message;
            if (!result.Success)
                return;

            _viewModel.LoadProjectSprites();
            if (result.SpriteId.HasValue)
                SelectSheetContainingSprite(result.SpriteId.Value);
            else
                LoadSheets();
        }

        private void FindSpriteButton_Click(object sender, RoutedEventArgs e)
        {
            if (!uint.TryParse(FindSpriteIdBox.Text, out uint spriteId))
            {
                _viewModel.StatusMessage = "Enter a valid sprite id to search.";
                return;
            }

            SelectSheetContainingSprite(spriteId);
        }

        private void TilesList_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed ||
                TilesList.SelectedItem is not SpriteSheetTileItem tile ||
                tile.Image is not BitmapSource image)
            {
                return;
            }

            var dataObject = new DataObject();
            dataObject.SetData(SpriteStudioDragDrop.DataFormat, new SpriteDragData
            {
                SourceKind = SpriteSourceKind.ProjectSprite,
                ProjectSpriteId = tile.SpriteId,
                DisplayName = $"Sprite {tile.SpriteId}",
                Image = image,
            });

            DragDrop.DoDragDrop(TilesList, dataObject, DragDropEffects.Copy);
        }

        private void TilesScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
                return;

            double delta = e.Delta > 0 ? 0.1 : -0.1;
            SheetZoom = Math.Clamp(SheetZoom + delta, 0.5, 4.0);
            e.Handled = true;
        }

        private BitmapSource ComposeSheetBitmap()
        {
            var visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ModernSheetSpriteType.AtlasPixelSize, ModernSheetSpriteType.AtlasPixelSize));

                int columns = ModernSheetSpriteType.AtlasPixelSize / _currentSheet.TileWidth;
                foreach (SpriteSheetTileItem tile in Tiles)
                {
                    if (tile.Image is not BitmapSource image)
                        continue;

                    int x = (tile.Index % columns) * _currentSheet.TileWidth;
                    int y = (tile.Index / columns) * _currentSheet.TileHeight;
                    context.DrawImage(image, new Rect(x, y, _currentSheet.TileWidth, _currentSheet.TileHeight));
                }
            }

            var bitmap = new RenderTargetBitmap(
                ModernSheetSpriteType.AtlasPixelSize,
                ModernSheetSpriteType.AtlasPixelSize,
                96,
                96,
                PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "sprite-sheet";

            string sanitized = Path.GetFileNameWithoutExtension(name);
            foreach (char invalid in Path.GetInvalidFileNameChars())
                sanitized = sanitized.Replace(invalid, '_');

            return string.IsNullOrWhiteSpace(sanitized) ? "sprite-sheet" : sanitized;
        }

        private static void ApplyTileDragEffect(object sender, DragEventArgs e)
        {
            bool canReplace = sender is FrameworkElement { DataContext: SpriteSheetTileItem } &&
                e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat);

            e.Effects = canReplace ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
    }

    public sealed class SheetTileSizeOption
    {
        public SheetTileSizeOption(int width, int height)
        {
            Width = width;
            Height = height;
            DisplayName = $"{width}x{height}";
        }

        public int Width { get; }
        public int Height { get; }
        public string DisplayName { get; }
    }
}
