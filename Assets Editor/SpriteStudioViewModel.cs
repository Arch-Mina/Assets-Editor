using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace Assets_Editor
{
    public sealed class SpriteStudioViewModel : INotifyPropertyChanged
    {
        private string _statusMessage;
        private string _projectSpriteFilter;
        private string _externalSpriteFilter;
        private int _externalSheetTileWidth;
        private int _externalSheetTileHeight;
        private List<SpritePaletteItem> _projectSprites = new();
        private ICollectionView _projectSpritesView;
        private readonly SemaphoreSlim _thumbnailSemaphore = new(1, 1);
        private readonly object _thumbnailLoadLock = new();
        private readonly HashSet<uint> _thumbnailLoadsQueued = new();

        public SpriteStudioViewModel(DatEditor host)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Repository = SpriteRepositoryFactory.Create(host);
            _projectSpritesView = CollectionViewSource.GetDefaultView(_projectSprites);
            ExternalSpritesView = CollectionViewSource.GetDefaultView(ExternalSprites);
            ExternalSpritesView.Filter = FilterExternalSprite;
            _externalSheetTileWidth = Repository.SpriteSize;
            _externalSheetTileHeight = Repository.SpriteSize;
            StatusMessage = "Sprite Studio ready.";
        }

        public DatEditor Host { get; }
        public ISpriteRepository Repository { get; }
        public ObservableCollection<SpritePaletteItem> ExternalSprites { get; } = new();
        public ICollectionView ProjectSpritesView
        {
            get => _projectSpritesView;
            private set
            {
                if (!ReferenceEquals(_projectSpritesView, value))
                {
                    _projectSpritesView = value;
                    OnPropertyChanged();
                }
            }
        }
        public ICollectionView ExternalSpritesView { get; }

        public string StatusMessage
        {
            get => _statusMessage;
            set
            {
                if (_statusMessage != value)
                {
                    _statusMessage = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// Raised when <see cref="ProjectSpriteFilter"/> parses as a sprite id that exists
        /// in the project list — the window should select and scroll to that item (no filtering).
        /// </summary>
        public event Action<SpritePaletteItem> ProjectSpriteNavigateRequested;

        public string ProjectSpriteFilter
        {
            get => _projectSpriteFilter;
            set
            {
                if (_projectSpriteFilter != value)
                {
                    _projectSpriteFilter = value;
                    OnPropertyChanged();
                    TryNavigateToProjectSpriteId(value);
                }
            }
        }

        public string ExternalSpriteFilter
        {
            get => _externalSpriteFilter;
            set
            {
                if (_externalSpriteFilter != value)
                {
                    _externalSpriteFilter = value;
                    OnPropertyChanged();
                    ExternalSpritesView.Refresh();
                }
            }
        }

        public int ExternalSheetTileWidth
        {
            get => _externalSheetTileWidth;
            set
            {
                int normalized = Math.Max(1, value);
                if (_externalSheetTileWidth != normalized)
                {
                    _externalSheetTileWidth = normalized;
                    OnPropertyChanged();
                }
            }
        }

        public int ExternalSheetTileHeight
        {
            get => _externalSheetTileHeight;
            set
            {
                int normalized = Math.Max(1, value);
                if (_externalSheetTileHeight != normalized)
                {
                    _externalSheetTileHeight = normalized;
                    OnPropertyChanged();
                }
            }
        }

        public void LoadProjectSprites()
        {
            lock (_thumbnailLoadLock)
                _thumbnailLoadsQueued.Clear();

            _projectSprites = MainWindow.AllSprList
                .Select(sprite => new SpritePaletteItem
                {
                    SourceKind = SpriteSourceKind.ProjectSprite,
                    ProjectSpriteId = sprite.Id,
                    Name = $"Sprite {sprite.Id}",
                    Image = sprite.Image,
                })
                .ToList();

            ProjectSpritesView = CollectionViewSource.GetDefaultView(_projectSprites);
            ProjectSpritesView.Refresh();

            StatusMessage = $"Loaded {_projectSprites.Count} project sprites.";
        }

        public void EnsureProjectThumbnail(SpritePaletteItem item)
        {
            if (item == null || item.SourceKind != SpriteSourceKind.ProjectSprite || item.Image != null || item.ProjectSpriteId == null)
                return;

            item.Image = Repository.GetSprite(item.ProjectSpriteId.Value);
        }

        public void QueueProjectThumbnail(SpritePaletteItem item)
        {
            if (item == null || item.SourceKind != SpriteSourceKind.ProjectSprite || item.Image != null || item.ProjectSpriteId == null)
                return;

            uint spriteId = item.ProjectSpriteId.Value;
            lock (_thumbnailLoadLock)
            {
                if (!_thumbnailLoadsQueued.Add(spriteId))
                    return;
            }

            _ = LoadProjectThumbnailAsync(item, spriteId);
        }

        private async Task LoadProjectThumbnailAsync(SpritePaletteItem item, uint spriteId)
        {
            await _thumbnailSemaphore.WaitAsync();
            try
            {
                BitmapSource image = await Task.Run(() => Repository.GetSprite(spriteId));
                if (image == null)
                    return;

                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (item.Image == null)
                        item.Image = image;
                });
            }
            catch
            {
                // Thumbnail failures should not block opening or using Sprite Studio.
            }
            finally
            {
                _thumbnailSemaphore.Release();
            }
        }

        public void AddExternalFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return;

            BitmapImage image = LoadBitmap(filePath);
            if (image == null)
                return;

            ExternalSprites.Add(new SpritePaletteItem
            {
                SourceKind = SpriteSourceKind.ExternalImage,
                SourcePath = filePath,
                Name = Path.GetFileName(filePath),
                Image = image,
            });
        }

        public int AddExternalFolder(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                return 0;

            int added = 0;
            foreach (string filePath in Directory.EnumerateFiles(folderPath))
            {
                if (!IsSupportedImage(filePath))
                    continue;

                AddExternalFile(filePath);
                added++;
            }

            StatusMessage = $"Loaded {added} external sprites from folder.";
            return added;
        }

        public int AddExternalSheetFile(string filePath, int tileWidth, int tileHeight)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return 0;

            BitmapImage sheet = LoadBitmap(filePath);
            if (sheet == null || tileWidth <= 0 || tileHeight <= 0)
                return 0;

            int added = 0;
            int columns = sheet.PixelWidth / tileWidth;
            int rows = sheet.PixelHeight / tileHeight;
            string baseName = Path.GetFileNameWithoutExtension(filePath);

            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < columns; x++)
                {
                    var tile = new CroppedBitmap(sheet, new Int32Rect(x * tileWidth, y * tileHeight, tileWidth, tileHeight));
                    tile.Freeze();
                    ExternalSprites.Add(new SpritePaletteItem
                    {
                        SourceKind = SpriteSourceKind.ExternalSheetTile,
                        SourcePath = filePath,
                        Name = $"{baseName}_{added + 1}",
                        Image = tile,
                    });
                    added++;
                }
            }

            StatusMessage = $"Loaded {added} tile(s) from external sheet.";
            return added;
        }

        public void RemoveExternalSprites(IEnumerable<SpritePaletteItem> items)
        {
            if (items == null)
                return;

            int removed = 0;
            foreach (SpritePaletteItem item in items.ToList())
            {
                if (ExternalSprites.Remove(item))
                    removed++;
            }

            StatusMessage = $"Removed {removed} external sprite(s).";
        }

        public void ClearExternalSprites()
        {
            int count = ExternalSprites.Count;
            ExternalSprites.Clear();
            StatusMessage = $"Cleared {count} external sprite(s).";
        }

        public SpriteDragData CreateDragData(SpritePaletteItem item)
        {
            if (item == null)
                return null;

            if (item.SourceKind == SpriteSourceKind.ProjectSprite && item.Image == null)
            {
                QueueProjectThumbnail(item);
                StatusMessage = $"Loading {item.Name}. Try dragging again in a moment.";
                return null;
            }

            return new SpriteDragData
            {
                SourceKind = item.SourceKind,
                ProjectSpriteId = item.ProjectSpriteId,
                SourcePath = item.SourcePath,
                DisplayName = item.Name,
                Image = item.Image as BitmapSource,
            };
        }

        private static bool IsSupportedImage(string filePath)
        {
            string ext = Path.GetExtension(filePath);
            return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
        }

        private static BitmapImage LoadBitmap(string filePath)
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(filePath, UriKind.Absolute);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch
            {
                return null;
            }
        }

        private void TryNavigateToProjectSpriteId(string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return;
            if (!uint.TryParse(filter.Trim(), out uint id))
                return;

            SpritePaletteItem match = _projectSprites.FirstOrDefault(s => s.ProjectSpriteId == id);
            if (match != null)
                ProjectSpriteNavigateRequested?.Invoke(match);
        }

        private bool FilterExternalSprite(object item)
        {
            if (item is not SpritePaletteItem sprite)
                return false;

            return MatchesFilter(sprite, ExternalSpriteFilter);
        }

        private static bool MatchesFilter(SpritePaletteItem sprite, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return true;

            string query = filter.Trim();
            if (sprite.ProjectSpriteId?.ToString().Contains(query, StringComparison.OrdinalIgnoreCase) == true)
                return true;

            if (sprite.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
                return true;

            return sprite.SourcePath?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
