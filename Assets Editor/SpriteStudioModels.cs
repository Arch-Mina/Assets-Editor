using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Assets_Editor
{
    public static class SpriteStudioDragDrop
    {
        public const string DataFormat = "AssetsEditor.SpriteStudio.SpriteDragData";
    }

    public enum SpriteSourceKind
    {
        ProjectSprite,
        ExternalImage,
        ExternalSheetTile,
        CanvasTemporary
    }

    public sealed class SpriteDragData
    {
        public SpriteSourceKind SourceKind { get; init; }
        public uint? ProjectSpriteId { get; init; }
        public BitmapSource Image { get; init; }
        public string SourcePath { get; init; }
        public string DisplayName { get; init; }
    }

    public sealed class SpriteSheetInfo
    {
        public string Name { get; init; }
        public string FilePath { get; init; }
        public int FirstSpriteId { get; init; }
        public int LastSpriteId { get; init; }
        public int TileWidth { get; init; }
        public int TileHeight { get; init; }
        public int SpriteType { get; init; }
    }

    public sealed class SpriteSheet
    {
        public SpriteSheetInfo Info { get; init; }
        public IReadOnlyList<BitmapSource> Tiles { get; init; } = Array.Empty<BitmapSource>();
    }

    public sealed class SpriteSheetTileItem : INotifyPropertyChanged
    {
        private ImageSource _image;

        public uint SpriteId { get; init; }
        public int Index { get; init; }
        public int TileWidth { get; init; }
        public int TileHeight { get; init; }

        public ImageSource Image
        {
            get => _image;
            set
            {
                if (!ReferenceEquals(_image, value))
                {
                    _image = value;
                    OnPropertyChanged();
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public sealed class SpriteEditResult
    {
        public bool Success { get; init; }
        public string Message { get; init; }
        public uint? SpriteId { get; init; }

        public static SpriteEditResult Ok(string message = null, uint? spriteId = null) =>
            new SpriteEditResult { Success = true, Message = message, SpriteId = spriteId };

        public static SpriteEditResult Fail(string message) =>
            new SpriteEditResult { Success = false, Message = message };
    }

    public sealed class ExternalSpriteSource
    {
        public string Path { get; init; }
        public string Name { get; init; }
        public BitmapSource Image { get; init; }
    }

    public sealed class SpritePaletteItem : INotifyPropertyChanged
    {
        private ImageSource _image;

        public SpriteSourceKind SourceKind { get; init; }
        public uint? ProjectSpriteId { get; init; }
        public string SourcePath { get; init; }
        public string Name { get; init; }

        public ImageSource Image
        {
            get => _image;
            set
            {
                if (!ReferenceEquals(_image, value))
                {
                    _image = value;
                    OnPropertyChanged();
                }
            }
        }

        public string DisplayId => ProjectSpriteId?.ToString() ?? "external";

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
