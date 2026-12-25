using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Buffers;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Memory;
using MaterialDesignThemes.Wpf;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Assets_Editor.Controls.SpriteStudio;
using Assets_Editor.Editor.SpriteStudio;

namespace Assets_Editor
{
    // P/Invoke declarations for rotsprite DLL
    public static class RotspriteDll
    {
        [DllImport("rotsprite.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int rotate_sprite(
            IntPtr pixels,
            int width,
            int height,
            float angle,
            IntPtr out_pixels);

        [DllImport("rotsprite.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int get_rotated_sprite_size(int width, int height, float angle);
    }

    // Data model for sprite sheet frame
    public class SpriteFrame
    {
        public string Name { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    // Data model for sprite list items
    public class SpriteItem : INotifyPropertyChanged
    {
        private string _name;
        private string _dimensions;
        private string _position;
        private double _x;
        private double _y;
        private double _width;
        private double _height;
        private bool _isVisible = true;

        public System.Windows.Controls.Image Image { get; set; }
        
        private BitmapSource _source;
        public BitmapSource Source 
        { 
            get => _source;
            set
            {
                _source = value;
                Imported = false;
                OnPropertyChanged();
            }
        }

        public bool Imported { get; set; }

        public string Name
        {
            get => _name;
            set
            {
                _name = value;
                OnPropertyChanged();
            }
        }

        public string Dimensions
        {
            get => _dimensions;
            set
            {
                _dimensions = value;
                OnPropertyChanged();
            }
        }

        public string Position
        {
            get => _position;
            set
            {
                _position = value;
                OnPropertyChanged();
            }
        }

        public double X
        {
            get => _x;
            set
            {
                _x = value;
                OnPropertyChanged();
            }
        }

        public double Y
        {
            get => _y;
            set
            {
                _y = value;
                OnPropertyChanged();
            }
        }

        public double Width
        {
            get => _width;
            set
            {
                _width = value;
                OnPropertyChanged();
            }
        }

        public double Height
        {
            get => _height;
            set
            {
                _height = value;
                OnPropertyChanged();
            }
        }

        public bool IsVisible
        {
            get => _isVisible;
            set
            {
                if (_isVisible == value)
                    return;
                _isVisible = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    // Extension methods for cleaner code
    public static class Extensions
    {
        public static double NaNToZero(this double value) => double.IsNaN(value) ? 0 : value;
    }

    // Image info for sprite operations (slicing, merging, etc.)
    public class ImageInfo
    {
        public System.Windows.Controls.Image Image { get; set; }
        public Rect Bounds { get; set; }

        public ImageInfo(System.Windows.Controls.Image image, Rect bounds)
        {
            Image = image ?? throw new ArgumentNullException(nameof(image));
            Bounds = bounds;
        }

        // Factory method to create ImageInfo from an Image element on canvas
        public static ImageInfo FromCanvasImage(System.Windows.Controls.Image image)
        {
            if (image == null) return null;
            
            double left = Canvas.GetLeft(image);
            double top = Canvas.GetTop(image);
            double width = image.Width;
            double height = image.Height;
            
            var bounds = new Rect(left, top, width, height);
            return new ImageInfo(image, bounds);
        }
    }

    // Simplified ImageSharp helper for Tibia (PNG/BMP only)
    public static class ImageSharpConverter
    {
        // Direct file operations for Tibia formats
        public static SixLabors.ImageSharp.Image<Rgba32> LoadImage(string filePath) => 
            SixLabors.ImageSharp.Image.Load<Rgba32>(filePath);

        public static void SaveImage(SixLabors.ImageSharp.Image<Rgba32> image, string filePath) => 
            image.Save(filePath);

        // Tibia-specific format support
        public static void SaveAsPng(SixLabors.ImageSharp.Image<Rgba32> image, string filePath) => 
            image.SaveAsPng(filePath);

        public static void SaveAsBmp(SixLabors.ImageSharp.Image<Rgba32> image, string filePath) => 
            image.SaveAsBmp(filePath);


        // WPF conversion (only when absolutely necessary)
        public static SixLabors.ImageSharp.Image<Rgba32> FromBitmapSource(BitmapSource bitmapSource) =>
            bitmapSource?.Format == PixelFormats.Bgra32
                ? SixLabors.ImageSharp.Image.LoadPixelData<Rgba32>(GetPixels(bitmapSource), bitmapSource.PixelWidth, bitmapSource.PixelHeight)
                : FromBitmapSource(new FormatConvertedBitmap(bitmapSource, PixelFormats.Bgra32, null, 0));

        public static BitmapSource ToBitmapSource(SixLabors.ImageSharp.Image<Rgba32> image) =>
            BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, GetPixels(image), image.Width * 4);

        // Memory-optimized pixel operations
        private static byte[] GetPixels(BitmapSource bitmapSource)
        {
            var pixels = new byte[bitmapSource.PixelWidth * bitmapSource.PixelHeight * 4];
            bitmapSource.CopyPixels(pixels, bitmapSource.PixelWidth * 4, 0);
            
            // Convert BGRA to RGBA for ImageSharp
            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte b = pixels[i];     // Blue
                byte g = pixels[i + 1]; // Green
                byte r = pixels[i + 2]; // Red
                byte a = pixels[i + 3]; // Alpha
                
                pixels[i] = r;     // Red
                pixels[i + 1] = g; // Green
                pixels[i + 2] = b; // Blue
                pixels[i + 3] = a; // Alpha
            }
            
            return pixels;
        }

        private static byte[] GetPixels(SixLabors.ImageSharp.Image<Rgba32> image)
        {
            var pixels = new byte[image.Width * image.Height * 4];
            image.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    for (int x = 0; x < row.Length; x++)
                    {
                        int i = (y * image.Width + x) * 4;
                        pixels[i] = row[x].B;
                        pixels[i + 1] = row[x].G;
                        pixels[i + 2] = row[x].R;
                        pixels[i + 3] = row[x].A;
                    }
                }
            });
            return pixels;
        }

        // Coordinate conversion helper
        public static SixLabors.ImageSharp.Rectangle ToImageSharpRect(
            Rect wpfRect, Rect imageBounds, int pixelWidth, int pixelHeight)
        {
            return new SixLabors.ImageSharp.Rectangle(
                (int)((wpfRect.X - imageBounds.X) * pixelWidth / imageBounds.Width),
                (int)((wpfRect.Y - imageBounds.Y) * pixelHeight / imageBounds.Height),
                (int)(wpfRect.Width * pixelWidth / imageBounds.Width),
                (int)(wpfRect.Height * pixelHeight / imageBounds.Height)
            );
        }

        // WPF Image to ImageSharp conversion
        public static SixLabors.ImageSharp.Image<Rgba32> ConvertImageToImageSharp(System.Windows.Controls.Image wpfImage) =>
            wpfImage?.Source is BitmapSource bitmapSource ? FromBitmapSource(bitmapSource) : null;
    }


    // Simplified ImageSharp operations for Tibia sprite editing
    public static class ImageSharpOperations
    {
        // Crop image - used for slicing
        public static SixLabors.ImageSharp.Image<Rgba32> CropImage(SixLabors.ImageSharp.Image<Rgba32> source, SixLabors.ImageSharp.Rectangle area) =>
            source.Clone(x => x.Crop(area));

        // Convert transparency to magenta - used for BMP export
        public static SixLabors.ImageSharp.Image<Rgba32> ConvertTransparencyToMagenta(SixLabors.ImageSharp.Image<Rgba32> source)
        {
            var result = source.Clone();
            result.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    for (int x = 0; x < row.Length; x++)
                    {
                        if (row[x].A == 0)
                            row[x] = new SixLabors.ImageSharp.PixelFormats.Rgba32(255, 0, 255, 255);
                    }
                }
            });
            return result;
        }
    }

    #region Sprite Clipboard Storage

    /// <summary>
    /// Internal clipboard for sprite data - preserves perfect transparency across instances
    /// </summary>
    public static class SpriteClipboard
    {
        private static List<ClipboardSpriteData> _clipboardData = new List<ClipboardSpriteData>();

        public class ClipboardSpriteData
        {
            public BitmapSource ImageSource { get; set; }
            public double RelativeX { get; set; }
            public double RelativeY { get; set; }
            public double Width { get; set; }
            public double Height { get; set; }
        }

        public static void Clear()
        {
            _clipboardData.Clear();
        }

        public static void SetData(List<ClipboardSpriteData> data)
        {
            _clipboardData = new List<ClipboardSpriteData>(data);
        }

        public static List<ClipboardSpriteData> GetData()
        {
            return new List<ClipboardSpriteData>(_clipboardData);
        }

        public static bool HasData => _clipboardData.Count > 0;

        public static int Count => _clipboardData.Count;
    }

    #endregion

    #region Undo/Redo System

    /// <summary>
    /// Command interface for undo/redo operations
    /// </summary>
    public interface IUndoCommand
    {
        void Execute();
        void Undo();
        string Description { get; }
    }

    /// <summary>
    /// Manages undo/redo command history
    /// </summary>
    public class UndoRedoManager
    {
        private const int MAX_UNDO_STEPS = 50;
        private readonly Stack<IUndoCommand> _undoStack = new Stack<IUndoCommand>();
        private readonly Stack<IUndoCommand> _redoStack = new Stack<IUndoCommand>();

        public int UndoCount => _undoStack.Count;
        public int RedoCount => _redoStack.Count;
        public bool CanUndo => _undoStack.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;

        public void ExecuteCommand(IUndoCommand command)
        {
            command.Execute();
            _undoStack.Push(command);
            _redoStack.Clear(); // Clear redo stack when new action is performed

            // Limit undo history
            if (_undoStack.Count > MAX_UNDO_STEPS)
            {
                var tempList = _undoStack.ToList();
                tempList.RemoveAt(tempList.Count - 1); // Remove oldest
                _undoStack.Clear();
                foreach (var cmd in tempList.AsEnumerable().Reverse())
                {
                    _undoStack.Push(cmd);
                }
            }
        }

        public void AddCommand(IUndoCommand command)
        {
            // For commands that are already executed
            _undoStack.Push(command);
            _redoStack.Clear();

            if (_undoStack.Count > MAX_UNDO_STEPS)
            {
                var tempList = _undoStack.ToList();
                tempList.RemoveAt(tempList.Count - 1);
                _undoStack.Clear();
                foreach (var cmd in tempList.AsEnumerable().Reverse())
                {
                    _undoStack.Push(cmd);
                }
            }
        }

        public string Undo()
        {
            if (_undoStack.Count > 0)
            {
                var command = _undoStack.Pop();
                command.Undo();
                _redoStack.Push(command);
                return command.Description;
            }
            return null;
        }

        public string Redo()
        {
            if (_redoStack.Count > 0)
            {
                var command = _redoStack.Pop();
                command.Execute();
                _undoStack.Push(command);
                return command.Description;
            }
            return null;
        }

        public void Clear()
        {
            _undoStack.Clear();
            _redoStack.Clear();
        }
    }

    /// <summary>
    /// Stores sprite state for undo/redo operations
    /// </summary>
    public class SpriteData
    {
        public BitmapSource Source { get; set; }
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public int ZIndex { get; set; }
        public string Name { get; set; }
    }

    /// <summary>
    /// Command for moving sprites
    /// </summary>
    public class MoveSpriteCommand : IUndoCommand
    {
        private readonly List<UIElement> _sprites;
        private readonly List<System.Windows.Point> _oldPositions;
        private readonly List<System.Windows.Point> _newPositions;
        private readonly SpriteCanvasEditor _editor;

        public string Description { get; }

        public MoveSpriteCommand(List<UIElement> sprites, List<System.Windows.Point> oldPositions, 
                                List<System.Windows.Point> newPositions, SpriteCanvasEditor editor)
        {
            _sprites = sprites;
            _oldPositions = oldPositions;
            _newPositions = newPositions;
            _editor = editor;

            if (sprites.Count == 1)
                Description = $"Move sprite to ({newPositions[0].X:F0}, {newPositions[0].Y:F0})";
            else
                Description = $"Move {sprites.Count} sprites";
        }

        public void Execute()
        {
            for (int i = 0; i < _sprites.Count; i++)
            {
                Canvas.SetLeft(_sprites[i], _newPositions[i].X);
                Canvas.SetTop(_sprites[i], _newPositions[i].Y);
            }
            _editor.UpdateSpriteListPositions();
            _editor.UpdateAllSelectionBorders();
        }

        public void Undo()
        {
            for (int i = 0; i < _sprites.Count; i++)
            {
                Canvas.SetLeft(_sprites[i], _oldPositions[i].X);
                Canvas.SetTop(_sprites[i], _oldPositions[i].Y);
            }
            _editor.UpdateSpriteListPositions();
            _editor.UpdateAllSelectionBorders();
        }
    }

    /// <summary>
    /// Command for deleting sprites
    /// </summary>
    public class DeleteSpritesCommand : IUndoCommand
    {
        private readonly List<UIElement> _deletedSprites;
        private readonly List<SpriteData> _spriteData;
        private readonly SpriteCanvasEditor _editor;

        public string Description { get; }

        public DeleteSpritesCommand(List<UIElement> sprites, SpriteCanvasEditor editor)
        {
            _deletedSprites = sprites;
            _editor = editor;
            Description = sprites.Count == 1 ? "Delete sprite" : $"Delete {sprites.Count} sprites";

            // Capture state BEFORE deletion
            _spriteData = new List<SpriteData>();
            foreach (var sprite in sprites)
            {
                if (sprite is System.Windows.Controls.Image img)
                {
                    _spriteData.Add(new SpriteData
                    {
                        Source = img.Source as BitmapSource,
                        Left = Canvas.GetLeft(sprite),
                        Top = Canvas.GetTop(sprite),
                        Width = img.Width,
                        Height = img.Height,
                        ZIndex = Panel.GetZIndex(sprite),
                        Name = $"Sprite_{DateTime.Now.Ticks}"
                    });
                }
            }
        }

        public void Execute()
        {
            // Already executed, this is for redo
            foreach (var sprite in _deletedSprites)
            {
                _editor.SpriteCanvas.Children.Remove(sprite);
                if (sprite is System.Windows.Controls.Image img)
                {
                    _editor.RemoveSpriteFromList(img);
                }
                _editor.RemoveSelectionBorder(sprite);
            }
            _editor.UpdateSpriteInfoBoxFromCanvas();
        }

        public void Undo()
        {
            for (int i = 0; i < _deletedSprites.Count; i++)
            {
                var sprite = _deletedSprites[i];
                var data = _spriteData[i];

                if (sprite is System.Windows.Controls.Image img)
                {
                    // Re-add sprite to canvas
                    _editor.SpriteCanvas.Children.Add(sprite);
                    Canvas.SetLeft(sprite, data.Left);
                    Canvas.SetTop(sprite, data.Top);
                    Panel.SetZIndex(sprite, data.ZIndex);
                    img.Source = data.Source;

                    _editor.AddSpriteToList(img);
                }
            }
            _editor.UpdateSpriteInfoBoxFromCanvas();
        }
    }

    /// <summary>
    /// Command for adding sprites
    /// </summary>
    public class AddSpriteCommand : IUndoCommand
    {
        private readonly System.Windows.Controls.Image _sprite;
        private readonly string _imagePath;
        private readonly SpriteCanvasEditor _editor;

        public string Description { get; }

        public AddSpriteCommand(System.Windows.Controls.Image sprite, string imagePath, SpriteCanvasEditor editor)
        {
            _sprite = sprite;
            _imagePath = imagePath;
            _editor = editor;
            Description = $"Add sprite: {System.IO.Path.GetFileName(imagePath)}";
        }

        public void Execute()
        {
            // Sprite already added by normal flow, this is for redo
            _editor.SpriteCanvas.Children.Add(_sprite);
            _editor.AddSpriteToList(_sprite, _imagePath);
        }

        public void Undo()
        {
            _editor.SpriteCanvas.Children.Remove(_sprite);
            _editor.RemoveSpriteFromList(_sprite);
            _editor.RemoveSelectionBorder(_sprite);
        }
    }

    /// <summary>
    /// Command for flip/rotate operations
    /// </summary>
    public class FlipRotateCommand : IUndoCommand
    {
        private readonly List<System.Windows.Controls.Image> _sprites;
        private readonly List<BitmapSource> _oldSources;
        private readonly List<BitmapSource> _newSources;
        private readonly SpriteCanvasEditor _editor;

        public string Description { get; }

        public FlipRotateCommand(List<System.Windows.Controls.Image> sprites, List<BitmapSource> oldSources, 
                                List<BitmapSource> newSources, string operation, SpriteCanvasEditor editor)
        {
            _sprites = sprites;
            _oldSources = oldSources;
            _newSources = newSources;
            _editor = editor;
            Description = sprites.Count == 1 ? $"{operation}" : $"{operation} ({sprites.Count} sprites)";
        }

        public void Execute()
        {
            for (int i = 0; i < _sprites.Count; i++)
            {
                var sprite = _sprites[i];
                var src = _newSources[i];
                sprite.Source = src;
                if (src != null)
                {
                    sprite.Width = src.PixelWidth;
                    sprite.Height = src.PixelHeight;
                }
                _editor?.UpdateSpriteItemFromCanvasPublic(sprite);
                if (_editor != null && _editor.GetSelectedElements().Contains(sprite))
                {
                    _editor.UpdateSelectionBorderPublic(sprite);
                }
            }
            _editor?.UpdateSelectedSpriteInfoPublic(_editor?.SpriteListBox?.SelectedItem as SpriteItem);
        }

        public void Undo()
        {
            for (int i = 0; i < _sprites.Count; i++)
            {
                var sprite = _sprites[i];
                var src = _oldSources[i];
                sprite.Source = src;
                if (src != null)
                {
                    sprite.Width = src.PixelWidth;
                    sprite.Height = src.PixelHeight;
                }
                _editor?.UpdateSpriteItemFromCanvasPublic(sprite);
                if (_editor != null && _editor.GetSelectedElements().Contains(sprite))
                {
                    _editor.UpdateSelectionBorderPublic(sprite);
                }
            }
            _editor?.UpdateSelectedSpriteInfoPublic(_editor?.SpriteListBox?.SelectedItem as SpriteItem);
        }
    }

    /// <summary>
    /// Command for HSL / ARGB color adjustment of one or more sprites.
    /// Mirrors FlipRotateCommand — stores before/after BitmapSource lists
    /// and swaps sprite.Source on Execute/Undo.
    /// </summary>
    public class ColorAdjustCommand : IUndoCommand
    {
        private readonly List<System.Windows.Controls.Image> _sprites;
        private readonly List<BitmapSource> _oldSources;
        private readonly List<BitmapSource> _newSources;
        private readonly SpriteCanvasEditor _editor;

        public string Description { get; }

        public ColorAdjustCommand(List<System.Windows.Controls.Image> sprites, List<BitmapSource> oldSources,
                                   List<BitmapSource> newSources, SpriteCanvasEditor editor)
        {
            _sprites = sprites;
            _oldSources = oldSources;
            _newSources = newSources;
            _editor = editor;
            Description = sprites.Count == 1 ? "Color adjust" : $"Color adjust ({sprites.Count} sprites)";
        }

        public void Execute()
        {
            for (int i = 0; i < _sprites.Count; i++)
            {
                var sprite = _sprites[i];
                var src = _newSources[i];
                sprite.Source = src;
                _editor?.UpdateSpriteItemFromCanvasPublic(sprite);
                if (_editor != null && _editor.GetSelectedElements().Contains(sprite))
                    _editor.UpdateSelectionBorderPublic(sprite);
            }
            _editor?.UpdateSelectedSpriteInfoPublic(_editor?.SpriteListBox?.SelectedItem as SpriteItem);
        }

        public void Undo()
        {
            for (int i = 0; i < _sprites.Count; i++)
            {
                var sprite = _sprites[i];
                var src = _oldSources[i];
                sprite.Source = src;
                _editor?.UpdateSpriteItemFromCanvasPublic(sprite);
                if (_editor != null && _editor.GetSelectedElements().Contains(sprite))
                    _editor.UpdateSelectionBorderPublic(sprite);
            }
            _editor?.UpdateSelectedSpriteInfoPublic(_editor?.SpriteListBox?.SelectedItem as SpriteItem);
        }
    }

    /// <summary>
    /// Command for brush tool pixel changes
    /// </summary>
    public class BrushPixelCommand : IUndoCommand
    {
        private readonly System.Windows.Controls.Image _sprite;
        private readonly BitmapSource _oldSource;
        private readonly BitmapSource _newSource;

        public string Description => "Brush pixels transparent";

        public BrushPixelCommand(System.Windows.Controls.Image sprite, BitmapSource oldSource, BitmapSource newSource)
        {
            _sprite = sprite;
            _oldSource = oldSource;
            _newSource = newSource;
        }

        public void Execute()
        {
            _sprite.Source = _newSource;
        }

        public void Undo()
        {
            _sprite.Source = _oldSource;
        }
    }

    /// <summary>
    /// Clears (makes transparent) masked pixels on one or more sprites.
    /// </summary>
    public class ClearMaskedPixelsCommand : IUndoCommand
    {
        private readonly List<System.Windows.Controls.Image> _sprites;
        private readonly List<BitmapSource> _oldSources;
        private readonly List<BitmapSource> _newSources;
        private readonly SpriteCanvasEditor _editor;

        public string Description { get; }

        public ClearMaskedPixelsCommand(
            List<System.Windows.Controls.Image> sprites,
            List<BitmapSource> oldSources,
            List<BitmapSource> newSources,
            SpriteCanvasEditor editor)
        {
            _sprites = sprites;
            _oldSources = oldSources;
            _newSources = newSources;
            _editor = editor;
            Description = sprites.Count == 1 ? "Clear selected pixels" : $"Clear selected pixels ({sprites.Count} sprites)";
        }

        public void Execute()
        {
            ApplySources(_newSources);
        }

        public void Undo()
        {
            ApplySources(_oldSources);
        }

        private void ApplySources(List<BitmapSource> sources)
        {
            for (int i = 0; i < _sprites.Count; i++)
            {
                var sprite = _sprites[i];
                sprite.Source = sources[i];
                _editor?.UpdateSpriteItemFromCanvasPublic(sprite);
                if (_editor != null && _editor.GetSelectedElements().Contains(sprite))
                    _editor.UpdateSelectionBorderPublic(sprite);
            }
            _editor?.UpdateSelectedSpriteInfoPublic(_editor?.SpriteListBox?.SelectedItem as SpriteItem);
        }
    }

    /// <summary>
    /// Command for magic wand pixel movement
    /// </summary>
    public class MagicWandPixelMoveCommand : IUndoCommand
    {
        private readonly System.Windows.Controls.Image _sprite;
        private readonly BitmapSource _oldSource;
        private readonly BitmapSource _newSource;
        private readonly HashSet<System.Windows.Point> _selectedPixels;
        private readonly int _deltaX;
        private readonly int _deltaY;

        public string Description => $"Move magic wand selection ({_deltaX}, {_deltaY})";

        public MagicWandPixelMoveCommand(System.Windows.Controls.Image sprite, BitmapSource oldSource, BitmapSource newSource, 
            HashSet<System.Windows.Point> selectedPixels, int deltaX, int deltaY)
        {
            _sprite = sprite;
            _oldSource = oldSource;
            _newSource = newSource;
            _selectedPixels = selectedPixels;
            _deltaX = deltaX;
            _deltaY = deltaY;
        }

        public void Execute()
        {
            _sprite.Source = _newSource;
        }

        public void Undo()
        {
            _sprite.Source = _oldSource;
        }
    }

    /// <summary>
    /// Command for standardizing sprite to multiple of 32
    /// </summary>
    public class StandardizeSpriteCommand : IUndoCommand
    {
        private readonly System.Windows.Controls.Image _sprite;
        private readonly BitmapSource _oldSource;
        private readonly BitmapSource _newSource;
        private readonly double _oldWidth;
        private readonly double _oldHeight;
        private readonly double _newWidth;
        private readonly double _newHeight;
        private readonly SpriteCanvasEditor _editor;

        public string Description => $"Standardize sprite to {_newWidth}x{_newHeight}";

        public StandardizeSpriteCommand(
            System.Windows.Controls.Image sprite, 
            BitmapSource oldSource, 
            BitmapSource newSource,
            double oldWidth,
            double oldHeight,
            double newWidth,
            double newHeight,
            SpriteCanvasEditor editor)
        {
            _sprite = sprite;
            _oldSource = oldSource;
            _newSource = newSource;
            _oldWidth = oldWidth;
            _oldHeight = oldHeight;
            _newWidth = newWidth;
            _newHeight = newHeight;
            _editor = editor;
        }

        public void Execute()
        {
            _sprite.Source = _newSource;
            _sprite.Width = _newWidth;
            _sprite.Height = _newHeight;
            
            _editor.UpdateSpriteItemFromCanvasPublic(_sprite);
            
            if (_editor.GetSelectedElements().Contains(_sprite))
            {
                _editor.UpdateSelectionBorderPublic(_sprite);
            }
            
            _editor.UpdateSelectedSpriteInfoPublic(_editor.SpriteListBox.SelectedItem as SpriteItem);
        }

        public void Undo()
        {
            _sprite.Source = _oldSource;
            _sprite.Width = _oldWidth;
            _sprite.Height = _oldHeight;
            
            _editor.UpdateSpriteItemFromCanvasPublic(_sprite);
            
            if (_editor.GetSelectedElements().Contains(_sprite))
            {
                _editor.UpdateSelectionBorderPublic(_sprite);
            }
            
            _editor.UpdateSelectedSpriteInfoPublic(_editor.SpriteListBox.SelectedItem as SpriteItem);
        }
    }

    /// <summary>
    /// Command for resizing a sprite's pixel canvas (expand/crop via handles).
    /// </summary>
    public class ResizeSpriteCanvasCommand : IUndoCommand
    {
        private readonly System.Windows.Controls.Image _sprite;
        private readonly BitmapSource _oldSource;
        private readonly BitmapSource _newSource;
        private readonly double _oldWidth;
        private readonly double _oldHeight;
        private readonly double _newWidth;
        private readonly double _newHeight;
        private readonly System.Windows.Point _oldPosition;
        private readonly System.Windows.Point _newPosition;
        private readonly SpriteCanvasEditor _editor;

        public string Description => $"Resize sprite canvas to {_newWidth:F0}x{_newHeight:F0}";

        public ResizeSpriteCanvasCommand(
            System.Windows.Controls.Image sprite,
            BitmapSource oldSource,
            BitmapSource newSource,
            double oldWidth,
            double oldHeight,
            double newWidth,
            double newHeight,
            System.Windows.Point oldPosition,
            System.Windows.Point newPosition,
            SpriteCanvasEditor editor)
        {
            _sprite = sprite;
            _oldSource = oldSource;
            _newSource = newSource;
            _oldWidth = oldWidth;
            _oldHeight = oldHeight;
            _newWidth = newWidth;
            _newHeight = newHeight;
            _oldPosition = oldPosition;
            _newPosition = newPosition;
            _editor = editor;
        }

        public void Execute() => Apply(_newSource, _newWidth, _newHeight, _newPosition);

        public void Undo() => Apply(_oldSource, _oldWidth, _oldHeight, _oldPosition);

        private void Apply(BitmapSource source, double width, double height, System.Windows.Point position)
        {
            _sprite.Source = source;
            _sprite.Width = width;
            _sprite.Height = height;
            Canvas.SetLeft(_sprite, position.X);
            Canvas.SetTop(_sprite, position.Y);

            _editor.UpdateSpriteItemFromCanvasPublic(_sprite);

            if (_editor.GetSelectedElements().Contains(_sprite))
                _editor.UpdateSelectionBorderPublic(_sprite);

            _editor.RefreshSpriteCanvasHandlesPublic();
            _editor.UpdateSelectedSpriteInfoPublic(_editor.SpriteListBox.SelectedItem as SpriteItem);
        }
    }

    /// <summary>
    /// Layer via Copy/Cut: add extracted sprites and optionally punch holes in sources.
    /// </summary>
    public class SelectionToLayerCommand : IUndoCommand
    {
        private readonly List<System.Windows.Controls.Image> _modifiedSprites;
        private readonly List<BitmapSource> _oldSources;
        private readonly List<BitmapSource> _newSources;
        private readonly List<System.Windows.Controls.Image> _newLayers;
        private readonly SpriteCanvasEditor _editor;
        private readonly bool _isCut;

        public string Description { get; }

        public SelectionToLayerCommand(
            List<System.Windows.Controls.Image> modifiedSprites,
            List<BitmapSource> oldSources,
            List<BitmapSource> newSources,
            List<System.Windows.Controls.Image> newLayers,
            bool isCut,
            SpriteCanvasEditor editor)
        {
            _modifiedSprites = modifiedSprites ?? new List<System.Windows.Controls.Image>();
            _oldSources = oldSources ?? new List<BitmapSource>();
            _newSources = newSources ?? new List<BitmapSource>();
            _newLayers = newLayers ?? new List<System.Windows.Controls.Image>();
            _isCut = isCut;
            _editor = editor;
            Description = _newLayers.Count == 1
                ? (_isCut ? "Layer via Cut" : "Layer via Copy")
                : (_isCut ? $"Layer via Cut ({_newLayers.Count} layers)" : $"Layer via Copy ({_newLayers.Count} layers)");
        }

        public void Execute()
        {
            for (int i = 0; i < _modifiedSprites.Count; i++)
            {
                _modifiedSprites[i].Source = _newSources[i];
                _editor.UpdateSpriteItemFromCanvasPublic(_modifiedSprites[i]);
                if (_editor.GetSelectedElements().Contains(_modifiedSprites[i]))
                    _editor.UpdateSelectionBorderPublic(_modifiedSprites[i]);
            }

            foreach (var layer in _newLayers)
            {
                if (!_editor.SpriteCanvas.Children.Contains(layer))
                {
                    _editor.SpriteCanvas.Children.Add(layer);
                    _editor.AddSpriteToList(layer);
                }
            }
        }

        public void Undo()
        {
            foreach (var layer in _newLayers)
            {
                _editor.SpriteCanvas.Children.Remove(layer);
                _editor.RemoveSpriteFromList(layer);
            }

            for (int i = 0; i < _modifiedSprites.Count; i++)
            {
                _modifiedSprites[i].Source = _oldSources[i];
                _editor.UpdateSpriteItemFromCanvasPublic(_modifiedSprites[i]);
                if (_editor.GetSelectedElements().Contains(_modifiedSprites[i]))
                    _editor.UpdateSelectionBorderPublic(_modifiedSprites[i]);
            }
        }
    }

    /// <summary>
    /// Extract opaque islands: add new sprites and optionally remove source sheets.
    /// </summary>
    public class IslandExtractCommand : IUndoCommand
    {
        private readonly List<System.Windows.Controls.Image> _removedSources;
        private readonly List<BitmapSource> _removedSourcesBitmaps;
        private readonly List<(double Left, double Top, double Width, double Height, int Z)> _removedLayouts;
        private readonly List<string> _removedNames;
        private readonly List<System.Windows.Controls.Image> _newLayers;
        private readonly SpriteCanvasEditor _editor;

        public string Description { get; }

        public IslandExtractCommand(
            List<System.Windows.Controls.Image> removedSources,
            List<BitmapSource> removedSourcesBitmaps,
            List<(double Left, double Top, double Width, double Height, int Z)> removedLayouts,
            List<string> removedNames,
            List<System.Windows.Controls.Image> newLayers,
            SpriteCanvasEditor editor)
        {
            _removedSources = removedSources ?? new List<System.Windows.Controls.Image>();
            _removedSourcesBitmaps = removedSourcesBitmaps ?? new List<BitmapSource>();
            _removedLayouts = removedLayouts ?? new List<(double, double, double, double, int)>();
            _removedNames = removedNames ?? new List<string>();
            _newLayers = newLayers ?? new List<System.Windows.Controls.Image>();
            _editor = editor;
            Description = $"Extract {_newLayers.Count} island(s)";
        }

        public void Execute()
        {
            foreach (var layer in _newLayers)
            {
                if (!_editor.SpriteCanvas.Children.Contains(layer))
                {
                    _editor.SpriteCanvas.Children.Add(layer);
                    _editor.AddSpriteToList(layer);
                }
            }

            foreach (var src in _removedSources)
            {
                _editor.SpriteCanvas.Children.Remove(src);
                _editor.RemoveSpriteFromList(src);
            }
        }

        public void Undo()
        {
            foreach (var layer in _newLayers)
            {
                _editor.SpriteCanvas.Children.Remove(layer);
                _editor.RemoveSpriteFromList(layer);
            }

            for (int i = 0; i < _removedSources.Count; i++)
            {
                var src = _removedSources[i];
                if (i < _removedSourcesBitmaps.Count)
                    src.Source = _removedSourcesBitmaps[i];
                if (i < _removedLayouts.Count)
                {
                    var layout = _removedLayouts[i];
                    Canvas.SetLeft(src, layout.Left);
                    Canvas.SetTop(src, layout.Top);
                    src.Width = layout.Width;
                    src.Height = layout.Height;
                    Panel.SetZIndex(src, layout.Z);
                }
                if (!_editor.SpriteCanvas.Children.Contains(src))
                {
                    _editor.SpriteCanvas.Children.Add(src);
                    string name = i < _removedNames.Count ? _removedNames[i] : null;
                    _editor.AddSpriteToList(src, name);
                }
            }
        }
    }

    /// <summary>
    /// Command for slicing sprites
    /// </summary>
    public class SliceSpriteCommand : IUndoCommand
    {
        private readonly System.Windows.Controls.Image _originalSprite;
        private readonly List<System.Windows.Controls.Image> _slicedSprites;
        private readonly SpriteData _originalData;
        private readonly SpriteCanvasEditor _editor;

        public string Description { get; }

        public SliceSpriteCommand(System.Windows.Controls.Image original, List<System.Windows.Controls.Image> sliced, SpriteCanvasEditor editor)
        {
            _originalSprite = original;
            _slicedSprites = sliced;
            _editor = editor;
            Description = $"Slice sprite into {sliced.Count} pieces";

            // Capture original sprite data
            _originalData = new SpriteData
            {
                Source = original.Source as BitmapSource,
                Left = Canvas.GetLeft(original),
                Top = Canvas.GetTop(original),
                Width = original.Width,
                Height = original.Height,
                ZIndex = Panel.GetZIndex(original)
            };
        }

        public void Execute()
        {
            // Remove original, add sliced pieces (already done in normal flow, this is for redo)
            _editor.SpriteCanvas.Children.Remove(_originalSprite);
            _editor.RemoveSpriteFromList(_originalSprite);

            foreach (var slice in _slicedSprites)
            {
                if (!_editor.SpriteCanvas.Children.Contains(slice))
                {
                    _editor.SpriteCanvas.Children.Add(slice);
                    _editor.AddSpriteToList(slice);
                }
            }
        }

        public void Undo()
        {
            // Remove all sliced pieces
            foreach (var slice in _slicedSprites)
            {
                _editor.SpriteCanvas.Children.Remove(slice);
                _editor.RemoveSpriteFromList(slice);
            }

            // Restore original sprite
            _editor.SpriteCanvas.Children.Add(_originalSprite);
            Canvas.SetLeft(_originalSprite, _originalData.Left);
            Canvas.SetTop(_originalSprite, _originalData.Top);
            Panel.SetZIndex(_originalSprite, _originalData.ZIndex);
            _originalSprite.Source = _originalData.Source;
            _originalSprite.Width = _originalData.Width;
            _originalSprite.Height = _originalData.Height;

            _editor.AddSpriteToList(_originalSprite);
        }
    }

    /// <summary>
    /// Command for merging sprites
    /// </summary>
    public class MergeSpritesCommand : IUndoCommand
    {
        private readonly List<System.Windows.Controls.Image> _originalSprites;
        private readonly List<SpriteData> _originalData;
        private readonly System.Windows.Controls.Image _mergedSprite;
        private readonly SpriteData _mergedData;
        private readonly SpriteCanvasEditor _editor;

        public string Description { get; }

        public MergeSpritesCommand(List<System.Windows.Controls.Image> originals, System.Windows.Controls.Image merged, SpriteCanvasEditor editor)
        {
            _originalSprites = originals;
            _mergedSprite = merged;
            _editor = editor;
            Description = $"Merge {originals.Count} sprites";

            // Capture original sprites data
            _originalData = new List<SpriteData>();
            foreach (var sprite in originals)
            {
                _originalData.Add(new SpriteData
                {
                    Source = sprite.Source as BitmapSource,
                    Left = Canvas.GetLeft(sprite),
                    Top = Canvas.GetTop(sprite),
                    Width = sprite.Width,
                    Height = sprite.Height,
                    ZIndex = Panel.GetZIndex(sprite)
                });
            }

            // Capture merged sprite data
            _mergedData = new SpriteData
            {
                Source = merged.Source as BitmapSource,
                Left = Canvas.GetLeft(merged),
                Top = Canvas.GetTop(merged),
                Width = merged.Width,
                Height = merged.Height,
                ZIndex = Panel.GetZIndex(merged)
            };
        }

        public void Execute()
        {
            // Remove originals, add merged (already done, this is for redo)
            foreach (var sprite in _originalSprites)
            {
                _editor.SpriteCanvas.Children.Remove(sprite);
                _editor.RemoveSpriteFromList(sprite);
            }

            if (!_editor.SpriteCanvas.Children.Contains(_mergedSprite))
            {
                _editor.SpriteCanvas.Children.Add(_mergedSprite);
                Canvas.SetLeft(_mergedSprite, _mergedData.Left);
                Canvas.SetTop(_mergedSprite, _mergedData.Top);
                Panel.SetZIndex(_mergedSprite, _mergedData.ZIndex);
                _editor.AddSpriteToList(_mergedSprite);
            }
        }

        public void Undo()
        {
            // Remove merged sprite
            _editor.SpriteCanvas.Children.Remove(_mergedSprite);
            _editor.RemoveSpriteFromList(_mergedSprite);

            // Restore all original sprites
            for (int i = 0; i < _originalSprites.Count; i++)
            {
                var sprite = _originalSprites[i];
                var data = _originalData[i];

                _editor.SpriteCanvas.Children.Add(sprite);
                Canvas.SetLeft(sprite, data.Left);
                Canvas.SetTop(sprite, data.Top);
                Panel.SetZIndex(sprite, data.ZIndex);
                sprite.Source = data.Source;
                sprite.Width = data.Width;
                sprite.Height = data.Height;

                _editor.AddSpriteToList(sprite);
            }
        }
    }

    #endregion

    public partial class SpriteCanvasEditor : UserControl, INotifyPropertyChanged
    {
        // Drag and drop state - cleaner approach
        private UIElement draggedElement = null;
        private UIElement selectedElement = null; // Track selected element for keyboard movement
        private System.Windows.Point mouseOffset;
        private bool _showGrid = true;
        private double _gridWidth = DEFAULT_GRID_SIZE;   // Individual cell width (Tibia standard)
        private double _gridHeight = DEFAULT_GRID_SIZE;  // Individual cell height (Tibia standard)
        private double _gridOffsetX = DEFAULT_GRID_OFFSET;    // Grid offset X
        private double _gridOffsetY = DEFAULT_GRID_OFFSET;    // Grid offset Y
        private double _gridTotalWidth = DEFAULT_GRID_TOTAL_SIZE;   // Total grid area width
        private double _gridTotalHeight = DEFAULT_GRID_TOTAL_SIZE;  // Total grid area height
        private bool _snapToGrid = true;
        private bool _updatingFromGuides = false; // Flag to prevent circular updates
        
        // Better dragging approach (using your exact logic)
        private bool isVerticalGuide = false;
        private double _zoomFactor = 1.0;
        private ScaleTransform _scaleTransform;
        
        // Fields for standardize dialog
        private SpriteItem _currentSpriteForStandardize;
        private float _lastRotateAngleDegrees = 45f;
        private System.Windows.Controls.Image _currentImageElementForStandardize;
        private BitmapSource _currentBitmapSourceForStandardize;
        
        // Fields for magic wand selection
        private bool _isMagicWandMode = false;
        private System.Windows.Controls.Image _selectedSpriteForMagicWand = null;
        private HashSet<System.Windows.Point> _selectedPixels = new HashSet<System.Windows.Point>();
        private readonly Dictionary<System.Windows.Controls.Image, PixelSelectionMask> _pixelSelectionMasks = new();
        private readonly Dictionary<System.Windows.Controls.Image, System.Windows.Controls.Image> _freeFormOverlaysBySprite = new();
        private System.Windows.Controls.Image _wandHoverPreviewOverlay;
        private System.Windows.Controls.Image _wandHoverPreviewSprite;
        private MagicWandOptionsPanel _magicWandOptionsPanel;
        private PixelRectSelectOptionsPanel _pixelRectSelectOptionsPanel;
        private AlignContentOptionsPanel _alignContentOptionsPanel;
        private IslandSplitOptionsPanel _islandSplitOptionsPanel;
        private bool _isAlignContentMode;
        private bool _isPickingContentPivot;
        private System.Windows.Controls.Image _contentPivotSprite;
        private int _contentPivotX;
        private int _contentPivotY;
        private double _contentPivotU;
        private double _contentPivotV;
        private bool _hasContentPivot;
        private Canvas _contentPivotOverlay;

        // Onion skin
        private OnionSkinOptionsPanel _onionSkinOptionsPanel;
        private bool _isOnionSkinEnabled;
        private readonly List<UIElement> _onionSkinOverlays = new List<UIElement>();
        private System.Windows.Controls.Image _onionPrevGhost;
        private System.Windows.Controls.Image _onionNextGhost;
        private FrameworkElement _onionPrevMarker;
        private FrameworkElement _onionNextMarker;
        private System.Windows.Controls.Image _onionManualPrev;
        private System.Windows.Controls.Image _onionManualNext;
        private enum OnionPickMode { None, Prev, Next }
        private OnionPickMode _onionPickMode = OnionPickMode.None;
        private const string OnionSkinTag = "OnionSkin";
        private const int OnionSkinZIndex = 450;

        // Mouse loupe preview
        private VisualBrush _loupeBrush;
        private double _loupeZoomFactor = 4.0;
        private const double LoupeViewPixelSize = 224.0;
        private System.Windows.Point _loupeLastCanvasPos;
        private bool _loupeHasPos;

        // Live composition preview
        private bool _isCompositionPreviewEnabled;
        private System.Windows.Controls.Image _compSlotA;
        private System.Windows.Controls.Image _compSlotB;
        private enum CompPickMode { None, SlotA, SlotB }
        private CompPickMode _compPickMode = CompPickMode.None;
        private DispatcherTimer _compositionPreviewTimer;

        // Animation timeline
        private bool _isAnimationTimelineEnabled;
        private bool _isTimelinePicking;
        private bool _timelinePlaying;
        private bool _timelineSyncingSelection;
        private DispatcherTimer _timelineLiveTimer;
        private DispatcherTimer _timelinePlayTimer;
        private const double TimelineBaseFrameMs = 100.0;
        private const double TimelineDockHeight = 250.0;

        // Opaque island split (spritesheet detect)
        private bool _isIslandSplitMode;
        private readonly List<IslandPreviewItem> _islandPreviews = new List<IslandPreviewItem>();
        private const string IslandOverlayTag = "IslandOverlay";
        private const int IslandOverlayZIndex = 980;

        private sealed class IslandPreviewItem
        {
            public System.Windows.Controls.Image SourceSprite;
            public OpaqueIsland Island;
            public bool Keep = true;
            public System.Windows.Shapes.Rectangle Overlay;
        }

        // Pixel rectangle select tool
        private bool _isPixelRectSelectMode;
        private bool _isDrawingPixelRect;
        private System.Windows.Controls.Image _pixelRectSprite;
        private System.Windows.Point _pixelRectStartCanvas;
        private System.Windows.Shapes.Rectangle _pixelRectPreviewRect;
        
        // Fields for magic wand selection dragging
        private bool _isDraggingMagicWandSelection = false;
        private System.Windows.Point _magicWandDragOffset;
        private System.Windows.Point _originalMagicWandPosition;
        private readonly Dictionary<System.Windows.Controls.Image, System.Windows.Point> _pixelDragOriginalOverlayPositions
            = new Dictionary<System.Windows.Controls.Image, System.Windows.Point>();
        
        // Fields for eyedropper tool
        private bool _isEyedropperMode = false;
        
        // Boundary-Locked Mirror/Slice tool state and overlays
        private bool _isBoundaryMirrorMode = false;
        private System.Windows.Controls.Image _boundaryMirrorSelectedSprite = null;
        private System.Windows.Shapes.Rectangle _boundaryMirrorBoundingBox = null;
        private System.Windows.Shapes.Ellipse _boundaryMirrorVertex1 = null;
        private System.Windows.Shapes.Ellipse _boundaryMirrorVertex2 = null;
        private System.Windows.Shapes.Line _boundaryMirrorAxisLine = null;
        private System.Windows.Shapes.Polygon _boundaryMirrorDirectionArrow = null;
        private Button _boundaryMirrorSliceButton = null;
        private Button _boundaryMirrorMirrorButton = null;
        private Border _boundaryMirrorAngleDisplay = null;
        private TextBlock _boundaryMirrorAngleText = null;
        private bool _isDraggingBoundaryVertex1 = false;
        private bool _isDraggingBoundaryVertex2 = false;
        private int _boundaryMirrorDirection = 1; // 1 or -1
        
        // Zoom constants — fine steps near 100%, larger steps at high zoom
        private const double MIN_ZOOM = 0.25;
        private const double MAX_ZOOM = 10.0;
        private const double ZoomStepFine = 0.05;    // under 200%
        private const double ZoomStepMedium = 0.25;  // 200%–500%
        private const double ZoomStepCoarse = 0.50;  // above 500%
        private const double ZoomFineUntil = 2.0;
        private const double ZoomMediumUntil = 5.0;
        
        // Canvas constants
        private const double CANVAS_SIZE = 10000.0;
        private const int CANVAS_SIZE_INT = 10000;
        
        // Grid constants - Tibia standard sprite size
        private const double DEFAULT_GRID_SIZE = 32.0;
        private const double DEFAULT_GRID_OFFSET = 0.0;
        private const double DEFAULT_GRID_TOTAL_SIZE = 384.0;
        private const double MIN_GUIDE_GAP = 32.0; // Minimum gap between offset and total guides
        
        // Ruler constants
        private const double RULER_MAJOR_TICK_INTERVAL = 100.0;
        private const double RULER_MINOR_TICK_INTERVAL = 50.0;
        private const double RULER_SMALLEST_TICK_INTERVAL = 10.0;
        
        // Selection border constants
        private const int SELECTION_BORDER_PADDING = 1;
        private const int SELECTION_BORDER_EXTRA_SIZE = 2;
        private const int SELECTION_RECTANGLE_ZINDEX = 1000;
        private const int SELECTION_BORDER_ZINDEX = 999;
        
        // Pixel movement constants
        private const int KEYBOARD_MOVE_DELTA = 1;
        private const int MIN_SELECTION_SIZE = 5;
        
        // Default element size (Tibia sprite standard)
        private const double DEFAULT_ELEMENT_SIZE = 32.0;
        
        // Selection tool state
        private bool _isSelectionMode = false;
        private bool _isSelecting = false;
        private bool _isDraggingSelection = false;
        private System.Windows.Point _selectionStart;
        private System.Windows.Point _selectionDragOffset;
        private System.Windows.Shapes.Rectangle _selectionRectangle;
        private System.Windows.Media.Animation.Storyboard _marchingAntsStoryboard;
        private System.Windows.Media.Animation.DoubleAnimation _marchingAntsAnimation;
        
        // Selection corner handles for resizing
        private List<System.Windows.Shapes.Rectangle> _selectionHandles = new List<System.Windows.Shapes.Rectangle>();
        private bool _isResizingSelection = false;
        private int _resizeHandleIndex = -1;

        // Sprite pixel-canvas resize handles (on selected sprite, like Select Area)
        private readonly List<System.Windows.Shapes.Rectangle> _spriteCanvasHandles = new();
        private bool _isResizingSpriteCanvas;
        private int _spriteCanvasResizeHandleIndex = -1;
        private System.Windows.Controls.Image _spriteCanvasResizeTarget;
        private double _spriteCanvasResizeOrigLeft;
        private double _spriteCanvasResizeOrigTop;
        private double _spriteCanvasResizeOrigWidth;
        private double _spriteCanvasResizeOrigHeight;
        private double _spriteCanvasResizeNewLeft;
        private double _spriteCanvasResizeNewTop;
        private double _spriteCanvasResizeNewWidth;
        private double _spriteCanvasResizeNewHeight;
        private double _spriteCanvasResizeGrabOffsetX;
        private double _spriteCanvasResizeGrabOffsetY;
        private const int MIN_SPRITE_CANVAS_SIZE = 1;
        private const int MAX_SPRITE_CANVAS_SIZE = 4096;
        
        // Object selection state
        private List<UIElement> _selectedElements = new List<UIElement>();
        private List<System.Windows.Shapes.Rectangle> _selectionBorders = new List<System.Windows.Shapes.Rectangle>();
        
        // Sprite list management - ObservableCollection for automatic UI updates
        private ObservableCollection<SpriteItem> _spriteItems = new ObservableCollection<SpriteItem>();
        private bool _updatingSpriteListSelection = false;
        
        // Drag and drop state
        private SpriteItem _draggedSpriteItem;
        private List<SpriteItem> _draggedSpriteItems = new List<SpriteItem>();
        private System.Windows.Point _dragStartPoint;
        
        // Middle mouse button panning state
        private bool _isPanning = false;
        private System.Windows.Point _panStartPoint;
        private double _panStartHorizontalOffset;
        private double _panStartVerticalOffset;
        
        // Undo/Redo system
        private UndoRedoManager _undoRedoManager = new UndoRedoManager();
        private Dictionary<UIElement, System.Windows.Point> _dragStartPositions = new Dictionary<UIElement, System.Windows.Point>();

        // Color adjustment (real-time HSL / ARGB) session state
        private readonly Dictionary<System.Windows.Controls.Image, BitmapSource> _colorAdjustOriginals
            = new Dictionary<System.Windows.Controls.Image, BitmapSource>();
        private bool _colorAdjustSessionActive = false;
        private bool _suppressColorAdjustPreview = false;
        private bool _colorAdjustInitialized = false;
        private System.Windows.Threading.DispatcherTimer _colorAdjustDebounceTimer;
        
        // Snackbar message queue for non-intrusive notifications
        private SnackbarMessageQueue _messageQueue;
        public SnackbarMessageQueue MessageQueue
        {
            get 
            {
                if (_messageQueue == null)
                {
                    _messageQueue = new SnackbarMessageQueue(TimeSpan.FromSeconds(2));
                }
                return _messageQueue;
            }
            set
            {
                _messageQueue = value;
                OnPropertyChanged(nameof(MessageQueue));
            }
        }

        // INotifyPropertyChanged implementation
        public event PropertyChangedEventHandler PropertyChanged;
        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public SpriteCanvasEditor()
        {
            // Set data context before InitializeComponent to avoid binding errors
            DataContext = this;
            
            InitializeComponent();
            
            // Ensure data context is set after initialization as well
            DataContext = this;

            _magicWandOptionsPanel = new MagicWandOptionsPanel();
            _magicWandOptionsPanel.SelectAllOpaqueRequested += (_, _) => SelectAllOpaqueOnActiveSprites();
            _pixelRectSelectOptionsPanel = new PixelRectSelectOptionsPanel();
            _alignContentOptionsPanel = new AlignContentOptionsPanel();
            _alignContentOptionsPanel.ApplyRequested += (_, _) => ApplyAlignContent();
            _alignContentOptionsPanel.PickPivotChanged += (_, _) => OnAlignContentPickPivotChanged();
            _alignContentOptionsPanel.ClearPivotRequested += (_, _) => ClearContentPivot();
            _alignContentOptionsPanel.SetPivotStatus("No pivot", false);
            _islandSplitOptionsPanel = new IslandSplitOptionsPanel();
            _islandSplitOptionsPanel.DetectRequested += (_, _) => DetectOpaqueIslands();
            _islandSplitOptionsPanel.ExtractRequested += (_, _) => ExtractOpaqueIslands();
            _islandSplitOptionsPanel.SelectAllRequested += (_, _) => SetAllIslandKeep(true);
            _islandSplitOptionsPanel.SelectNoneRequested += (_, _) => SetAllIslandKeep(false);
            _onionSkinOptionsPanel = new OnionSkinOptionsPanel();
            _onionSkinOptionsPanel.OptionsChanged += (_, _) => RefreshOnionSkin();
            _onionSkinOptionsPanel.PickModeChanged += (_, _) => OnOnionSkinPickModeChanged();
            _onionSkinOptionsPanel.ClearManualRequested += (_, _) => ClearOnionManualNeighbors();
            _onionSkinOptionsPanel.SetAssignmentStatus("Auto neighbors", false);

            if (CompositionPreviewHost != null)
            {
                CompositionPreviewHost.OptionsChanged += (_, _) => RefreshCompositionPreview();
                CompositionPreviewHost.PickModeChanged += (_, _) => OnCompositionPickModeChanged();
                CompositionPreviewHost.ClearPicksRequested += (_, _) => ClearCompositionPicks();
            }

            if (AnimationTimelineHost != null)
            {
                AnimationTimelineHost.AddSelectedRequested += (_, _) => TimelineAddSelected();
                AnimationTimelineHost.PickModeChanged += (_, _) => OnTimelinePickModeChanged();
                AnimationTimelineHost.RemoveRequested += (_, _) => TimelineRemovePlayhead();
                AnimationTimelineHost.ClearRequested += (_, _) => TimelineClear();
                AnimationTimelineHost.PlayPauseRequested += (_, _) => TimelineTogglePlay();
                AnimationTimelineHost.StopRequested += (_, _) => TimelineStop();
                AnimationTimelineHost.PrevRequested += (_, _) => TimelineStep(-1);
                AnimationTimelineHost.NextRequested += (_, _) => TimelineStep(1);
                AnimationTimelineHost.PlayheadChanged += (_, _) => OnTimelinePlayheadChangedByUser();
                AnimationTimelineHost.FramesReordered += (_, _) => RefreshTimelinePreview();
            }
            
            InitializeCanvas();
            InitializeLoupe();
            UpdateRulers();
            DrawGrid();
            DrawPixelGrid();
            InitializeSpriteListEvents();
            InitializeColorAdjust();
            Unloaded += SpriteCanvasEditor_Unloaded;

            if (StandardizeDialogHost != null)
                StandardizeDialogHost.DialogClosing += StandardizeDialogHost_DialogClosing;
        }

        private void StandardizeDialogHost_DialogClosing(object sender, MaterialDesignThemes.Wpf.DialogClosingEventArgs e)
        {
            _currentBitmapSourceForStandardize = null;
            _currentSpriteForStandardize = null;
            _currentImageElementForStandardize = null;
        }

        private void SpriteCanvasEditor_Unloaded(object sender, RoutedEventArgs e)
        {
            Unloaded -= SpriteCanvasEditor_Unloaded;
            if (SpriteListBox != null)
                SpriteListBox.SelectionChanged -= SpriteListBox_SelectionChanged;
            if (_colorAdjustDebounceTimer != null)
            {
                _colorAdjustDebounceTimer.Stop();
                _colorAdjustDebounceTimer.Tick -= ColorAdjustDebounceTimer_Tick;
                _colorAdjustDebounceTimer = null;
            }
            StopCompositionPreviewTimer();
            StopTimelineTimers();
            _colorAdjustOriginals.Clear();
            _colorAdjustSessionActive = false;
            _undoRedoManager?.Clear();
            _currentBitmapSourceForStandardize = null;
            _currentSpriteForStandardize = null;
            _currentImageElementForStandardize = null;
            if (StandardizeDialogHost != null)
                StandardizeDialogHost.DialogClosing -= StandardizeDialogHost_DialogClosing;
        }

        /// <summary>
        /// Shows a non-intrusive snackbar notification for informational messages
        /// </summary>
        private void ShowNotification(string message)
        {
            MessageQueue.Enqueue(message, "CLOSE", _ => { /* do nothing, just close */ }, null, false, true, TimeSpan.FromSeconds(2));
        }

        private void InitializeCanvas()
        {
            // Set up initial canvas properties
            SpriteCanvas.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(45, 45, 45));
            // Set up zoom transform on the zoom container
            _scaleTransform = new ScaleTransform();
            ZoomContainer.RenderTransform = _scaleTransform;
            ZoomContainer.RenderTransformOrigin = new System.Windows.Point(0, 0); // Top-left origin
            
            // Set initial size
            UpdateZoomContainerSize();
            
            // Initialize selection rectangle
            InitializeSelectionRectangle();
            InitializeBoundaryMirrorOverlays();
            
            // Set global pixel art rendering options
            RenderOptions.SetBitmapScalingMode(SpriteCanvas, BitmapScalingMode.NearestNeighbor);
                        
            // Update status bar
            UpdateStatusBar();
            
            // Make sure the UserControl can receive keyboard events
            this.Focus();
        }

        private void InitializeBoundaryMirrorOverlays()
        {
            _boundaryMirrorBoundingBox = new System.Windows.Shapes.Rectangle
            {
                Stroke = Brushes.SkyBlue,
                StrokeThickness = 1.5,
                StrokeDashArray = new DoubleCollection { 6, 4 },
                Fill = Brushes.Transparent,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            SpriteCanvas.Children.Add(_boundaryMirrorBoundingBox);
            Panel.SetZIndex(_boundaryMirrorBoundingBox, 1000);

            _boundaryMirrorAxisLine = new System.Windows.Shapes.Line
            {
                Stroke = Brushes.Orange,
                StrokeThickness = 1.5,
                StrokeDashArray = new DoubleCollection { 4, 4 },
                Visibility = Visibility.Collapsed
            };
            SpriteCanvas.Children.Add(_boundaryMirrorAxisLine);
            Panel.SetZIndex(_boundaryMirrorAxisLine, 1000);

            _boundaryMirrorVertex1 = new System.Windows.Shapes.Ellipse
            {
                Width = 12,
                Height = 12,
                Fill = Brushes.Red,
                Stroke = Brushes.White,
                StrokeThickness = 1,
                Visibility = Visibility.Collapsed,
                Cursor = Cursors.Hand
            };
            _boundaryMirrorVertex1.MouseLeftButtonDown += (s, e) => { if (_isBoundaryMirrorMode) { _isDraggingBoundaryVertex1 = true; SpriteCanvas.CaptureMouse(); e.Handled = true; } };
            _boundaryMirrorVertex1.MouseLeftButtonUp += (s, e) => { if (_isBoundaryMirrorMode) { _isDraggingBoundaryVertex1 = false; SpriteCanvas.ReleaseMouseCapture(); e.Handled = true; } };
            SpriteCanvas.Children.Add(_boundaryMirrorVertex1);
            Panel.SetZIndex(_boundaryMirrorVertex1, 1001);

            _boundaryMirrorVertex2 = new System.Windows.Shapes.Ellipse
            {
                Width = 12,
                Height = 12,
                Fill = Brushes.Red,
                Stroke = Brushes.White,
                StrokeThickness = 1,
                Visibility = Visibility.Collapsed,
                Cursor = Cursors.Hand
            };
            _boundaryMirrorVertex2.MouseLeftButtonDown += (s, e) => { if (_isBoundaryMirrorMode) { _isDraggingBoundaryVertex2 = true; SpriteCanvas.CaptureMouse(); e.Handled = true; } };
            _boundaryMirrorVertex2.MouseLeftButtonUp += (s, e) => { if (_isBoundaryMirrorMode) { _isDraggingBoundaryVertex2 = false; SpriteCanvas.ReleaseMouseCapture(); e.Handled = true; } };
            SpriteCanvas.Children.Add(_boundaryMirrorVertex2);
            Panel.SetZIndex(_boundaryMirrorVertex2, 1001);

            _boundaryMirrorDirectionArrow = new System.Windows.Shapes.Polygon
            {
                Fill = Brushes.LimeGreen,
                Stroke = Brushes.White,
                StrokeThickness = 1,
                Visibility = Visibility.Collapsed
            };
            _boundaryMirrorDirectionArrow.MouseLeftButtonUp += (s, e) => { if (_isBoundaryMirrorMode) { _boundaryMirrorDirection *= -1; UpdateBoundaryMirrorOverlays(); e.Handled = true; } };
            SpriteCanvas.Children.Add(_boundaryMirrorDirectionArrow);
            Panel.SetZIndex(_boundaryMirrorDirectionArrow, 1001);

            _boundaryMirrorSliceButton = new Button
            {
                Content = "Slice",
                Background = Brushes.IndianRed,
                Foreground = Brushes.White,
                Padding = new Thickness(4, 1, 4, 1),
                Width = 56,
                Height = 22,
                FontSize = 10,
                Visibility = Visibility.Collapsed
            };
            _boundaryMirrorSliceButton.Click += (s, e) => { if (_isBoundaryMirrorMode) PerformBoundarySlice(); };
            SpriteCanvas.Children.Add(_boundaryMirrorSliceButton);
            Panel.SetZIndex(_boundaryMirrorSliceButton, 1002);

            _boundaryMirrorMirrorButton = new Button
            {
                Content = "Mirror",
                Background = Brushes.RoyalBlue,
                Foreground = Brushes.White,
                Padding = new Thickness(4, 1, 4, 1),
                Width = 56,
                Height = 22,
                FontSize = 10,
                Visibility = Visibility.Collapsed
            };
            _boundaryMirrorMirrorButton.Click += (s, e) => { if (_isBoundaryMirrorMode) PerformBoundaryMirror(); };
            SpriteCanvas.Children.Add(_boundaryMirrorMirrorButton);
            Panel.SetZIndex(_boundaryMirrorMirrorButton, 1002);

            _boundaryMirrorAngleText = new TextBlock
            {
                Foreground = Brushes.Orange,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(2, 1, 2, 1),
                FontSize = 10
            };
            _boundaryMirrorAngleDisplay = new Border
            {
                Background = Brushes.White,
                BorderBrush = Brushes.Orange,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(3, 1, 3, 1),
                Child = _boundaryMirrorAngleText,
                Visibility = Visibility.Collapsed
            };
            SpriteCanvas.Children.Add(_boundaryMirrorAngleDisplay);
            Panel.SetZIndex(_boundaryMirrorAngleDisplay, 1002);
        }

        private void InitializeSelectionRectangle()
        {
            _selectionRectangle = new System.Windows.Shapes.Rectangle
            {
                Stroke = Brushes.White, // High contrast white stroke
                StrokeThickness = 1.5, // Will be updated with zoom
                Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(30, 0, 120, 215)), // Subtle blue fill with transparency
                StrokeDashArray = new DoubleCollection { 4, 4 }, // Will be updated with zoom
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = true // Allow hit testing for dragging
            };
            
            // Add to canvas but keep it on top
            SpriteCanvas.Children.Add(_selectionRectangle);
            Panel.SetZIndex(_selectionRectangle, SELECTION_RECTANGLE_ZINDEX);
            
            // Start marching ants animation
            StartMarchingAntsAnimation();
        }

        /// <summary>
        /// Creates and starts the marching ants animation for the selection rectangle
        /// </summary>
        private void StartMarchingAntsAnimation()
        {
            if (_selectionRectangle == null) return;

            // Create the animation for the stroke dash offset
            _marchingAntsAnimation = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = 0,
                To = 8, // Total dash length (4 + 4)
                Duration = TimeSpan.FromSeconds(0.5),
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
            };

            // Create storyboard
            _marchingAntsStoryboard = new System.Windows.Media.Animation.Storyboard();
            _marchingAntsStoryboard.Children.Add(_marchingAntsAnimation);

            // Set the target property
            System.Windows.Media.Animation.Storyboard.SetTarget(_marchingAntsAnimation, _selectionRectangle);
            System.Windows.Media.Animation.Storyboard.SetTargetProperty(_marchingAntsAnimation, 
                new PropertyPath("(Shape.StrokeDashOffset)"));

            // Start the animation
            _marchingAntsStoryboard.Begin();
        }

        /// <summary>
        /// Stops the marching ants animation
        /// </summary>
        private void StopMarchingAntsAnimation()
        {
            _marchingAntsStoryboard?.Stop();
        }

        /// <summary>
        /// Converts a desired on-screen pixel thickness to canvas units under the current zoom.
        /// Shapes live inside a scaled transform, so raw StrokeThickness grows with zoom unless divided.
        /// </summary>
        private double CanvasStrokeForScreenPixels(double screenPixels = 1.25) =>
            Math.Max(0.02, screenPixels / Math.Max(_zoomFactor, 0.001));

        private DoubleCollection CanvasDashForScreenPixels(double dashScreen = 4, double gapScreen = 2.5) =>
            new DoubleCollection
            {
                Math.Max(0.15, dashScreen / Math.Max(_zoomFactor, 0.001)),
                Math.Max(0.1, gapScreen / Math.Max(_zoomFactor, 0.001))
            };

        /// <summary>
        /// Updates selection rectangle styling based on current zoom level
        /// </summary>
        private void UpdateSelectionStyling()
        {
            if (_selectionRectangle != null)
            {
                // Keep ~1.25px on screen regardless of zoom
                _selectionRectangle.StrokeThickness = CanvasStrokeForScreenPixels(1.25);
                _selectionRectangle.StrokeDashArray = CanvasDashForScreenPixels(3, 2.5);
            }

            UpdateSpriteSelectionBorderStyling();
        }

        /// <summary>
        /// Keeps per-sprite orange selection outlines thin and fine-dashed at any zoom.
        /// </summary>
        private void UpdateSpriteSelectionBorderStyling()
        {
            double thickness = CanvasStrokeForScreenPixels(1.0);
            var dashes = CanvasDashForScreenPixels(2.5, 2.0);
            foreach (var border in _selectionBorders)
            {
                if (border == null)
                    continue;
                border.StrokeThickness = thickness;
                border.StrokeDashArray = dashes;
            }
        }

        private void UpdatePixelRectPreviewStyling()
        {
            if (_pixelRectPreviewRect == null)
                return;

            _pixelRectPreviewRect.StrokeThickness = CanvasStrokeForScreenPixels(1.25);
            _pixelRectPreviewRect.StrokeDashArray = CanvasDashForScreenPixels(4, 2.5);
        }

        /// <summary>
        /// Creates corner handles for the selection rectangle
        /// </summary>
        private void CreateSelectionHandles()
        {
            // Clear existing handles
            ClearSelectionHandles();

            if (_selectionRectangle == null || _selectionRectangle.Visibility != Visibility.Visible) return;

            // Create 8 handles (corners and midpoints)
            for (int i = 0; i < 8; i++)
            {
                var handleSize = Math.Max(0.5, 8 / _zoomFactor); // ~8 screen px across zoom
                var handle = new System.Windows.Shapes.Rectangle
                {
                    Width = handleSize,
                    Height = handleSize,
                    Fill = Brushes.White,
                    Stroke = Brushes.Black,
                    StrokeThickness = CanvasStrokeForScreenPixels(1),
                    IsHitTestVisible = true,
                    Cursor = GetHandleCursor(i),
                    Tag = i // Store handle index for identification
                };

                // Add mouse event handlers for resizing
                handle.MouseLeftButtonDown += Handle_MouseLeftButtonDown;
                handle.MouseLeftButtonUp += Handle_MouseLeftButtonUp;

                SpriteCanvas.Children.Add(handle);
                Panel.SetZIndex(handle, 1000); // High Z-index to ensure handles are on top
                _selectionHandles.Add(handle);
            }

            UpdateSelectionHandles();
            
        }

        /// <summary>
        /// Updates existing handles with new zoom scaling
        /// </summary>
        private void UpdateHandleScaling()
        {
            if (_selectionHandles.Count == 0) return;

            var handleSize = Math.Max(0.5, 8 / _zoomFactor);
            var strokeThickness = CanvasStrokeForScreenPixels(1);

            foreach (var handle in _selectionHandles)
            {
                handle.Width = handleSize;
                handle.Height = handleSize;
                handle.StrokeThickness = strokeThickness;
            }
        }

        /// <summary>
        /// Updates the position of selection handles
        /// </summary>
        private void UpdateSelectionHandles()
        {
            if (_selectionRectangle == null || _selectionRectangle.Visibility != Visibility.Visible) return;

            // If handles don't exist or count is wrong, recreate them
            if (_selectionHandles.Count != 8)
            {
                CreateSelectionHandles();
                return;
            }

            double left = Canvas.GetLeft(_selectionRectangle);
            double top = Canvas.GetTop(_selectionRectangle);
            double width = _selectionRectangle.Width;
            double height = _selectionRectangle.Height;

            // Calculate handle size and offset based on zoom
            var handleSize = Math.Max(0.5, 8 / _zoomFactor);
            var handleOffset = handleSize / 2;

            // Position all handles efficiently
            var positions = new[]
            {
                (left - handleOffset, top - handleOffset), // Top-left
                (left + width / 2 - handleOffset, top - handleOffset), // Top-center
                (left + width - handleOffset, top - handleOffset), // Top-right
                (left + width - handleOffset, top + height / 2 - handleOffset), // Right-center
                (left + width - handleOffset, top + height - handleOffset), // Bottom-right
                (left + width / 2 - handleOffset, top + height - handleOffset), // Bottom-center
                (left - handleOffset, top + height - handleOffset), // Bottom-left
                (left - handleOffset, top + height / 2 - handleOffset) // Left-center
            };

            for (int i = 0; i < 8; i++)
            {
                Canvas.SetLeft(_selectionHandles[i], positions[i].Item1);
                Canvas.SetTop(_selectionHandles[i], positions[i].Item2);
            }
        }

        /// <summary>
        /// Gets the appropriate cursor for a handle index
        /// </summary>
        private Cursor GetHandleCursor(int handleIndex)
        {
            return handleIndex switch
            {
                0 or 4 => Cursors.SizeNWSE, // Corner handles
                1 or 5 => Cursors.SizeNS,    // Top/bottom center
                2 or 6 => Cursors.SizeNESW,  // Corner handles
                3 or 7 => Cursors.SizeWE,    // Left/right center
                _ => Cursors.Arrow
            };
        }

        /// <summary>
        /// Clears all selection handles
        /// </summary>
        private void ClearSelectionHandles()
        {
            foreach (var handle in _selectionHandles)
            {
                SpriteCanvas.Children.Remove(handle);
            }
            _selectionHandles.Clear();
        }

        /// <summary>
        /// Checks if the clicked element is a selection handle
        /// </summary>
        private bool IsClickingOnHandle(object source)
        {
            return source is System.Windows.Shapes.Rectangle rectangle && 
                   rectangle.Tag is int && 
                   _selectionHandles.Contains(rectangle);
        }

        /// <summary>
        /// Handles mouse down on selection handles for resizing
        /// </summary>
        private void Handle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is System.Windows.Shapes.Rectangle handle && handle.Tag is int handleIndex)
            {
                _isResizingSelection = true;
                _resizeHandleIndex = handleIndex;
                SpriteCanvas.CaptureMouse();
                e.Handled = true; // Prevent triggering new selection
                
                // Stop any existing selection mode
                _isSelecting = false;
                _isDraggingSelection = false;
            }
        }


        /// <summary>
        /// Handles mouse up on selection handles
        /// </summary>
        private void Handle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_isResizingSelection)
            {
                _isResizingSelection = false;
                _resizeHandleIndex = -1;
                SpriteCanvas.ReleaseMouseCapture();
                e.Handled = true; // Prevent triggering other mouse events
            }
        }

        /// <summary>
        /// Resizes the selection based on handle being dragged
        /// </summary>
        private void ResizeSelection(System.Windows.Point mousePos)
        {
            if (_selectionRectangle == null || _resizeHandleIndex < 0) return;

            double currentLeft = Canvas.GetLeft(_selectionRectangle);
            double currentTop = Canvas.GetTop(_selectionRectangle);
            double currentWidth = _selectionRectangle.Width;
            double currentHeight = _selectionRectangle.Height;

            double newLeft = currentLeft;
            double newTop = currentTop;
            double newWidth = currentWidth;
            double newHeight = currentHeight;

            // Apply resize based on handle index
            switch (_resizeHandleIndex)
            {
                case 0: // Top-left
                    newLeft = mousePos.X;
                    newTop = mousePos.Y;
                    newWidth = currentWidth + (currentLeft - newLeft);
                    newHeight = currentHeight + (currentTop - newTop);
                    break;
                case 1: // Top-center
                    newTop = mousePos.Y;
                    newHeight = currentHeight + (currentTop - newTop);
                    break;
                case 2: // Top-right
                    newTop = mousePos.Y;
                    newWidth = mousePos.X - currentLeft;
                    newHeight = currentHeight + (currentTop - newTop);
                    break;
                case 3: // Right-center
                    newWidth = mousePos.X - currentLeft;
                    break;
                case 4: // Bottom-right
                    newWidth = mousePos.X - currentLeft;
                    newHeight = mousePos.Y - currentTop;
                    break;
                case 5: // Bottom-center
                    newHeight = mousePos.Y - currentTop;
                    break;
                case 6: // Bottom-left
                    newLeft = mousePos.X;
                    newWidth = currentWidth + (currentLeft - newLeft);
                    newHeight = mousePos.Y - currentTop;
                    break;
                case 7: // Left-center
                    newLeft = mousePos.X;
                    newWidth = currentWidth + (currentLeft - newLeft);
                    break;
            }

            // Apply snap-to-grid if enabled
            if (_snapToGrid)
            {
                var topLeft = SnapToGrid(new System.Windows.Point(newLeft, newTop));
                var bottomRight = SnapToGrid(new System.Windows.Point(newLeft + newWidth, newTop + newHeight));
                
                newLeft = topLeft.X;
                newTop = topLeft.Y;
                newWidth = bottomRight.X - newLeft;
                newHeight = bottomRight.Y - newTop;
            }

            // Ensure minimum size
            if (newWidth < 10) 
            {
                if (_resizeHandleIndex == 0 || _resizeHandleIndex == 6 || _resizeHandleIndex == 7)
                    newLeft = currentLeft + currentWidth - 10;
                newWidth = 10;
            }
            if (newHeight < 10) 
            {
                if (_resizeHandleIndex == 0 || _resizeHandleIndex == 1 || _resizeHandleIndex == 2)
                    newTop = currentTop + currentHeight - 10;
                newHeight = 10;
            }

            // Update selection rectangle
            Canvas.SetLeft(_selectionRectangle, newLeft);
            Canvas.SetTop(_selectionRectangle, newTop);
            _selectionRectangle.Width = newWidth;
            _selectionRectangle.Height = newHeight;

            // Update handles
            UpdateSelectionHandles();
            
            // Update selection size display
            UpdateSelectionSizeDisplay();
        }

        #region Sprite Canvas Resize Handles

        private System.Windows.Controls.Image GetSingleSelectedSprite()
        {
            if (_selectedElements.Count != 1)
                return null;
            if (_selectedElements[0] is not System.Windows.Controls.Image image)
                return null;
            return IsActualSpriteImage(image) ? image : null;
        }

        private bool CanShowSpriteCanvasHandles()
        {
            if (_isSelectionMode || _isBoundaryMirrorMode || _isResizingSelection)
                return false;
            if (_isSelecting || _isDrawingPixelRect)
                return false;
            return GetSingleSelectedSprite() != null;
        }

        public void RefreshSpriteCanvasHandlesPublic() => RefreshSpriteCanvasHandles();

        private void RefreshSpriteCanvasHandles()
        {
            if (!CanShowSpriteCanvasHandles())
            {
                ClearSpriteCanvasHandles();
                return;
            }

            if (_spriteCanvasHandles.Count != 8)
                CreateSpriteCanvasHandles();
            else
                UpdateSpriteCanvasHandles();
        }

        private void CreateSpriteCanvasHandles()
        {
            ClearSpriteCanvasHandles();
            if (!CanShowSpriteCanvasHandles())
                return;

            for (int i = 0; i < 8; i++)
            {
                var handleSize = Math.Max(0.5, 8 / _zoomFactor);
                var handle = new System.Windows.Shapes.Rectangle
                {
                    Width = handleSize,
                    Height = handleSize,
                    Fill = Brushes.White,
                    Stroke = Brushes.DodgerBlue,
                    StrokeThickness = CanvasStrokeForScreenPixels(1),
                    IsHitTestVisible = true,
                    Cursor = GetHandleCursor(i),
                    Tag = i
                };

                handle.MouseLeftButtonDown += SpriteCanvasHandle_MouseLeftButtonDown;
                SpriteCanvas.Children.Add(handle);
                Panel.SetZIndex(handle, 1001);
                _spriteCanvasHandles.Add(handle);
            }

            UpdateSpriteCanvasHandles();
        }

        private void ClearSpriteCanvasHandles()
        {
            foreach (var handle in _spriteCanvasHandles)
                SpriteCanvas.Children.Remove(handle);
            _spriteCanvasHandles.Clear();
        }

        private void UpdateSpriteCanvasHandles()
        {
            var sprite = GetSingleSelectedSprite();
            if (sprite == null || _spriteCanvasHandles.Count != 8)
                return;

            double left, top, width, height;
            if (_isResizingSpriteCanvas)
            {
                left = _spriteCanvasResizeNewLeft;
                top = _spriteCanvasResizeNewTop;
                width = _spriteCanvasResizeNewWidth;
                height = _spriteCanvasResizeNewHeight;
            }
            else
            {
                var (sx, sy) = GetCanvasPosition(sprite);
                var (sw, sh) = GetSpriteCanvasSize(sprite);
                left = sx;
                top = sy;
                width = sw;
                height = sh;
            }

            var handleSize = Math.Max(0.5, 8 / _zoomFactor);
            var handleOffset = handleSize / 2;
            var strokeThickness = CanvasStrokeForScreenPixels(1);

            var positions = new[]
            {
                (left - handleOffset, top - handleOffset),
                (left + width / 2 - handleOffset, top - handleOffset),
                (left + width - handleOffset, top - handleOffset),
                (left + width - handleOffset, top + height / 2 - handleOffset),
                (left + width - handleOffset, top + height - handleOffset),
                (left + width / 2 - handleOffset, top + height - handleOffset),
                (left - handleOffset, top + height - handleOffset),
                (left - handleOffset, top + height / 2 - handleOffset)
            };

            for (int i = 0; i < 8; i++)
            {
                _spriteCanvasHandles[i].Width = handleSize;
                _spriteCanvasHandles[i].Height = handleSize;
                _spriteCanvasHandles[i].StrokeThickness = strokeThickness;
                Canvas.SetLeft(_spriteCanvasHandles[i], positions[i].Item1);
                Canvas.SetTop(_spriteCanvasHandles[i], positions[i].Item2);
            }
        }

        private bool IsClickingOnSpriteCanvasHandle(object source) =>
            source is System.Windows.Shapes.Rectangle rectangle &&
            rectangle.Tag is int &&
            _spriteCanvasHandles.Contains(rectangle);

        private static (double width, double height) GetSpriteCanvasSize(System.Windows.Controls.Image sprite)
        {
            if (sprite?.Source is BitmapSource bs)
                return (bs.PixelWidth, bs.PixelHeight);
            if (sprite != null && sprite.Width > 0 && sprite.Height > 0)
                return (sprite.Width, sprite.Height);
            return (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);
        }

        private void SpriteCanvasHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not System.Windows.Shapes.Rectangle handle || handle.Tag is not int handleIndex)
                return;

            var sprite = GetSingleSelectedSprite();
            if (sprite == null)
                return;

            var (left, top) = GetCanvasPosition(sprite);
            var (width, height) = GetSpriteCanvasSize(sprite);
            var mousePos = e.GetPosition(SpriteCanvas);

            double right = left + width;
            double bottom = top + height;

            // Keep the grabbed point on the handle so the edge does not jump on first move
            _spriteCanvasResizeGrabOffsetX = handleIndex switch
            {
                0 or 6 or 7 => mousePos.X - left,   // left edge
                2 or 3 or 4 => mousePos.X - right,  // right edge
                _ => 0
            };
            _spriteCanvasResizeGrabOffsetY = handleIndex switch
            {
                0 or 1 or 2 => mousePos.Y - top,     // top edge
                4 or 5 or 6 => mousePos.Y - bottom,  // bottom edge
                _ => 0
            };

            _isResizingSpriteCanvas = true;
            _spriteCanvasResizeHandleIndex = handleIndex;
            _spriteCanvasResizeTarget = sprite;
            _spriteCanvasResizeOrigLeft = left;
            _spriteCanvasResizeOrigTop = top;
            _spriteCanvasResizeOrigWidth = width;
            _spriteCanvasResizeOrigHeight = height;
            _spriteCanvasResizeNewLeft = left;
            _spriteCanvasResizeNewTop = top;
            _spriteCanvasResizeNewWidth = width;
            _spriteCanvasResizeNewHeight = height;

            SpriteCanvas.CaptureMouse();
            e.Handled = true;
            ShowNotification("Resizing sprite canvas…");
        }

        private bool HandleSpriteCanvasResizing(System.Windows.Point mousePos)
        {
            if (!_isResizingSpriteCanvas || _spriteCanvasResizeHandleIndex < 0 || _spriteCanvasResizeTarget == null)
                return false;

            // Apply grab offset so the edge follows the cursor without snapping
            double edgeX = mousePos.X - _spriteCanvasResizeGrabOffsetX;
            double edgeY = mousePos.Y - _spriteCanvasResizeGrabOffsetY;

            double origLeft = _spriteCanvasResizeOrigLeft;
            double origTop = _spriteCanvasResizeOrigTop;
            double fixedRight = origLeft + _spriteCanvasResizeOrigWidth;
            double fixedBottom = origTop + _spriteCanvasResizeOrigHeight;

            double newLeft = origLeft;
            double newTop = origTop;
            double newRight = fixedRight;
            double newBottom = fixedBottom;

            switch (_spriteCanvasResizeHandleIndex)
            {
                case 0: // Top-left
                    newLeft = edgeX;
                    newTop = edgeY;
                    break;
                case 1: // Top-center
                    newTop = edgeY;
                    break;
                case 2: // Top-right
                    newRight = edgeX;
                    newTop = edgeY;
                    break;
                case 3: // Right-center
                    newRight = edgeX;
                    break;
                case 4: // Bottom-right
                    newRight = edgeX;
                    newBottom = edgeY;
                    break;
                case 5: // Bottom-center
                    newBottom = edgeY;
                    break;
                case 6: // Bottom-left
                    newLeft = edgeX;
                    newBottom = edgeY;
                    break;
                case 7: // Left-center
                    newLeft = edgeX;
                    break;
            }

            // Snap to whole pixels, keeping the fixed opposite edge stable
            newLeft = Math.Round(newLeft);
            newTop = Math.Round(newTop);
            newRight = Math.Round(newRight);
            newBottom = Math.Round(newBottom);

            double newWidth = newRight - newLeft;
            double newHeight = newBottom - newTop;

            if (newWidth < MIN_SPRITE_CANVAS_SIZE)
            {
                if (_spriteCanvasResizeHandleIndex is 0 or 6 or 7)
                    newLeft = Math.Round(fixedRight) - MIN_SPRITE_CANVAS_SIZE;
                else
                    newRight = newLeft + MIN_SPRITE_CANVAS_SIZE;
                newWidth = MIN_SPRITE_CANVAS_SIZE;
            }
            if (newHeight < MIN_SPRITE_CANVAS_SIZE)
            {
                if (_spriteCanvasResizeHandleIndex is 0 or 1 or 2)
                    newTop = Math.Round(fixedBottom) - MIN_SPRITE_CANVAS_SIZE;
                else
                    newBottom = newTop + MIN_SPRITE_CANVAS_SIZE;
                newHeight = MIN_SPRITE_CANVAS_SIZE;
            }

            if (newWidth > MAX_SPRITE_CANVAS_SIZE)
            {
                if (_spriteCanvasResizeHandleIndex is 0 or 6 or 7)
                    newLeft = Math.Round(fixedRight) - MAX_SPRITE_CANVAS_SIZE;
                newWidth = MAX_SPRITE_CANVAS_SIZE;
            }
            if (newHeight > MAX_SPRITE_CANVAS_SIZE)
            {
                if (_spriteCanvasResizeHandleIndex is 0 or 1 or 2)
                    newTop = Math.Round(fixedBottom) - MAX_SPRITE_CANVAS_SIZE;
                newHeight = MAX_SPRITE_CANVAS_SIZE;
            }

            _spriteCanvasResizeNewLeft = newLeft;
            _spriteCanvasResizeNewTop = newTop;
            _spriteCanvasResizeNewWidth = newWidth;
            _spriteCanvasResizeNewHeight = newHeight;

            // Live-update selection border to preview new canvas
            int borderIndex = _selectedElements.IndexOf(_spriteCanvasResizeTarget);
            if (borderIndex >= 0 && borderIndex < _selectionBorders.Count)
            {
                var border = _selectionBorders[borderIndex];
                Canvas.SetLeft(border, newLeft - SELECTION_BORDER_PADDING);
                Canvas.SetTop(border, newTop - SELECTION_BORDER_PADDING);
                border.Width = newWidth + SELECTION_BORDER_EXTRA_SIZE;
                border.Height = newHeight + SELECTION_BORDER_EXTRA_SIZE;
            }

            UpdateSpriteCanvasHandles();

            if (SelectionSizeText != null)
                SelectionSizeText.Text = $"Canvas: {newLeft:F0},{newTop:F0} | {newWidth:F0} × {newHeight:F0}";

            return true;
        }

        private void CommitSpriteCanvasResize()
        {
            var sprite = _spriteCanvasResizeTarget;
            if (sprite == null || sprite.Source is not BitmapSource oldSource)
            {
                CancelSpriteCanvasResize();
                return;
            }

            int newLeft = (int)Math.Round(_spriteCanvasResizeNewLeft);
            int newTop = (int)Math.Round(_spriteCanvasResizeNewTop);
            int newW = Math.Max(MIN_SPRITE_CANVAS_SIZE, (int)Math.Round(_spriteCanvasResizeNewWidth));
            int newH = Math.Max(MIN_SPRITE_CANVAS_SIZE, (int)Math.Round(_spriteCanvasResizeNewHeight));
            newW = Math.Min(MAX_SPRITE_CANVAS_SIZE, newW);
            newH = Math.Min(MAX_SPRITE_CANVAS_SIZE, newH);

            int origLeft = (int)Math.Round(_spriteCanvasResizeOrigLeft);
            int origTop = (int)Math.Round(_spriteCanvasResizeOrigTop);
            int origW = (int)Math.Round(_spriteCanvasResizeOrigWidth);
            int origH = (int)Math.Round(_spriteCanvasResizeOrigHeight);

            // No change
            if (newLeft == origLeft && newTop == origTop && newW == origW && newH == origH)
            {
                CancelSpriteCanvasResize();
                UpdateSelectionBorder(sprite);
                RefreshSpriteCanvasHandles();
                return;
            }

            int contentOffsetX = origLeft - newLeft;
            int contentOffsetY = origTop - newTop;

            using var imageSharp = ImageSharpConverter.FromBitmapSource(oldSource);
            if (imageSharp == null)
            {
                CancelSpriteCanvasResize();
                return;
            }

            using var resized = new Image<Rgba32>(newW, newH);
            resized.Mutate(ctx =>
                ctx.DrawImage(imageSharp, new SixLabors.ImageSharp.Point(contentOffsetX, contentOffsetY), 1f));

            var newSource = ImageSharpConverter.ToBitmapSource(resized);
            var oldPos = new System.Windows.Point(origLeft, origTop);
            var newPos = new System.Windows.Point(newLeft, newTop);

            // Pixel masks become invalid after canvas geometry changes
            ClearPixelMaskSelectionOnly();

            var command = new ResizeSpriteCanvasCommand(
                sprite,
                oldSource,
                newSource,
                origW,
                origH,
                newW,
                newH,
                oldPos,
                newPos,
                this);

            CancelSpriteCanvasResize();
            command.Execute();
            _undoRedoManager.AddCommand(command);

            ShowNotification($"✅ Sprite canvas resized to {newW}×{newH}");
        }

        private void CancelSpriteCanvasResize()
        {
            _isResizingSpriteCanvas = false;
            _spriteCanvasResizeHandleIndex = -1;
            _spriteCanvasResizeTarget = null;
        }

        #endregion

        private void UpdateStatusBar()
        {
            if (ZoomText == null || GridText == null)
                return;
                
            ZoomText.Text = $"Zoom: {_zoomFactor * 100:F0}%";
            string offsetText = (_gridOffsetX != 0 || _gridOffsetY != 0) ? $", Offset: {_gridOffsetX:F0},{_gridOffsetY:F0}" : "";
            string totalAreaText = $", Total: {_gridTotalWidth:F0}x{_gridTotalHeight:F0}";
            GridText.Text = $"Grid: {_gridWidth:F0}x{_gridHeight:F0}{offsetText}{totalAreaText}, {(_showGrid ? "ON" : "OFF")}";
            
            UpdateSelectionSizeDisplay();
        }

        /// <summary>
        /// Updates the selection size and position display in the status bar
        /// </summary>
        private void UpdateSelectionSizeDisplay()
        {
            if (SelectionSizeText == null) return;

            if (HasPixelMaskSelection())
            {
                int spriteCount = _pixelSelectionMasks.Count;
                int pixelCount = GetTotalPixelMaskCount();
                SelectionSizeText.Text = spriteCount == 1
                    ? $"Selection: {pixelCount} px"
                    : $"Selection: {pixelCount} px ({spriteCount} sprites)";
            }
            else if (_selectionRectangle != null && _selectionRectangle.Visibility == Visibility.Visible)
            {
                double left = Canvas.GetLeft(_selectionRectangle);
                double top = Canvas.GetTop(_selectionRectangle);
                double width = _selectionRectangle.Width;
                double height = _selectionRectangle.Height;
                SelectionSizeText.Text = $"Selection: {left:F0},{top:F0} | {width:F0} × {height:F0}";
            }
            else
            {
                SelectionSizeText.Text = "Selection: None";
            }
        }

        private void UpdateZoomContainerSize()
        {
            if (ZoomBorder == null) return;
            
            // Set the ZoomBorder size to the zoomed canvas size
            // This tells the ScrollViewer how much space the content actually takes
            double zoomedWidth = CANVAS_SIZE * _zoomFactor;
            double zoomedHeight = CANVAS_SIZE * _zoomFactor;
            
            ZoomBorder.Width = zoomedWidth;
            ZoomBorder.Height = zoomedHeight;
        }

        private void UpdateGridGuidePositions()
        {
            if (GridOffsetXGuide == null || GridOffsetYGuide == null || 
                GridTotalWidthGuide == null || GridTotalHeightGuide == null)
                return;
            
            // Calculate total positions
            double totalWidthPos = _gridOffsetX + _gridTotalWidth;
            double totalHeightPos = _gridOffsetY + _gridTotalHeight;
            
            // Update total size values
            _gridTotalWidth = totalWidthPos - _gridOffsetX;
            _gridTotalHeight = totalHeightPos - _gridOffsetY;
            
            // Set guide positions
            Canvas.SetLeft(GridOffsetXGuide, _gridOffsetX);
            Canvas.SetTop(GridOffsetYGuide, _gridOffsetY);
            Canvas.SetLeft(GridTotalWidthGuide, totalWidthPos);
            Canvas.SetTop(GridTotalHeightGuide, totalHeightPos);
            
            // Update zoom-independent sizing
            double inverseZoom = 1.0 / _zoomFactor;
            GridOffsetXGuide.Width = 1.0 * inverseZoom;
            GridOffsetYGuide.Height = 1.0 * inverseZoom;
            GridTotalWidthGuide.Width = 1.0 * inverseZoom;
            GridTotalHeightGuide.Height = 1.0 * inverseZoom;
            
            // Update UI elements
            UpdateTextBoxes();
            UpdateStatusBar();
        }

        private void DrawGrid()
        {
            if (GridOverlay == null)
                return;
                
            if (!_showGrid) 
            {
                GridOverlay.Children.Clear();
                return;
            }

            GridOverlay.Children.Clear();
            
            // Calculate zoom-independent thickness for grid lines
            double inverseZoom = 1.0 / _zoomFactor;
            double gridThickness = 0.5 * inverseZoom;
            
            // Draw vertical lines with offset
            for (double x = _gridOffsetX; x <= CANVAS_SIZE; x += _gridWidth)
            {
                if (x >= 0) // Only draw lines within bounds
                {
                    Line verticalLine = new Line
                    {
                        X1 = x,
                        Y1 = 0,
                        X2 = x,
                        Y2 = CANVAS_SIZE,
                        Stroke = Brushes.Gray,
                        StrokeThickness = gridThickness
                    };
                    GridOverlay.Children.Add(verticalLine);
                }
            }
            
            // Draw lines to the left of offset if needed
            for (double x = _gridOffsetX - _gridWidth; x >= 0; x -= _gridWidth)
            {
                Line verticalLine = new Line
                {
                    X1 = x,
                    Y1 = 0,
                    X2 = x,
                    Y2 = CANVAS_SIZE,
                    Stroke = Brushes.Gray,
                    StrokeThickness = gridThickness
                };
                GridOverlay.Children.Add(verticalLine);
            }
            
            // Draw horizontal lines with offset
            for (double y = _gridOffsetY; y <= CANVAS_SIZE; y += _gridHeight)
            {
                if (y >= 0) // Only draw lines within bounds
                {
                    Line horizontalLine = new Line
                    {
                        X1 = 0,
                        Y1 = y,
                        X2 = CANVAS_SIZE,
                        Y2 = y,
                        Stroke = Brushes.Gray,
                        StrokeThickness = gridThickness
                    };
                    GridOverlay.Children.Add(horizontalLine);
                }
            }
            
            // Draw lines above offset if needed
            for (double y = _gridOffsetY - _gridHeight; y >= 0; y -= _gridHeight)
            {
                Line horizontalLine = new Line
                {
                    X1 = 0,
                    Y1 = y,
                    X2 = CANVAS_SIZE,
                    Y2 = y,
                    Stroke = Brushes.Gray,
                    StrokeThickness = gridThickness
                };
                GridOverlay.Children.Add(horizontalLine);
            }
            
            // Update grid control guides
            UpdateGridGuidePositions();
        }

        /// <summary>
        /// Draws pixel grid overlay for high zoom levels (700%+)
        /// </summary>
        private void DrawPixelGrid()
        {
            if (PixelGridOverlay == null)
                return;

            // Only show pixel grid at high zoom levels (700%+)
            if (_zoomFactor < 7.0)
            {
                PixelGridOverlay.Visibility = Visibility.Collapsed;
                return;
            }

            PixelGridOverlay.Visibility = Visibility.Visible;
            PixelGridOverlay.Children.Clear();

            // Calculate visible area based on scroll position and zoom
            var scrollX = CanvasScrollViewer?.HorizontalOffset ?? 0;
            var scrollY = CanvasScrollViewer?.VerticalOffset ?? 0;
            var viewportWidth = CanvasScrollViewer?.ViewportWidth ?? 1000;
            var viewportHeight = CanvasScrollViewer?.ViewportHeight ?? 1000;

            // Convert viewport coordinates to canvas coordinates with small margin
            var startX = Math.Max(0, (int)(scrollX / _zoomFactor) - 5);
            var startY = Math.Max(0, (int)(scrollY / _zoomFactor) - 5);
            var endX = Math.Min(CANVAS_SIZE, (int)((scrollX + viewportWidth) / _zoomFactor) + 5);
            var endY = Math.Min(CANVAS_SIZE, (int)((scrollY + viewportHeight) / _zoomFactor) + 5);

            // Calculate pixel grid thickness based on zoom
            var pixelGridThickness = Math.Max(0.2, 0.5 / _zoomFactor);

            // Create DrawingVisual for efficient rendering
            var drawingVisual = new DrawingVisual();
            using (var drawingContext = drawingVisual.RenderOpen())
            {
                var gridPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromArgb(153, 211, 211, 211)), pixelGridThickness);
                gridPen.Freeze();

                // Draw vertical lines
                for (int x = startX; x <= endX; x++)
                {
                    drawingContext.DrawLine(gridPen, new System.Windows.Point(x, startY), new System.Windows.Point(x, endY));
                }

                // Draw horizontal lines
                for (int y = startY; y <= endY; y++)
                {
                    drawingContext.DrawLine(gridPen, new System.Windows.Point(startX, y), new System.Windows.Point(endX, y));
                }
            }

            // Add to overlay with high Z-index
            var visualHost = new VisualHost(drawingVisual);
            PixelGridOverlay.Children.Add(visualHost);
            Panel.SetZIndex(PixelGridOverlay, 2000);
        }

        /// <summary>
        /// Helper class to host DrawingVisual in Canvas
        /// </summary>
        private class VisualHost : UIElement
        {
            private readonly DrawingVisual _visual;

            public VisualHost(DrawingVisual visual)
            {
                _visual = visual;
                AddVisualChild(_visual);
            }

            protected override int VisualChildrenCount => 1;
            protected override Visual GetVisualChild(int index) => _visual;
        }

        private void UpdateRulers()
        {
            if (TopRuler == null || LeftRuler == null)
                return;
                
            // Clear existing ruler markings
            TopRuler.Children.Clear();
            LeftRuler.Children.Clear();
            
            double zoom = _zoomFactor;
            double offsetX = CanvasScrollViewer.HorizontalOffset;
            double offsetY = CanvasScrollViewer.VerticalOffset;
            
            // Draw top ruler
            for (double x = 0; x <= CANVAS_SIZE; x += RULER_SMALLEST_TICK_INTERVAL)
            {
                double screenX = (x * zoom) - offsetX;
                if (screenX >= 0 && screenX <= TopRuler.ActualWidth)
                {
                    Line tick = new Line
                    {
                        X1 = screenX,
                        Y1 = x % RULER_MAJOR_TICK_INTERVAL == 0 ? 10 : (x % RULER_MINOR_TICK_INTERVAL == 0 ? 15 : 20),
                        X2 = screenX,
                        Y2 = 25,
                        Stroke = Brushes.Black,
                        StrokeThickness = 0.5
                    };
                    TopRuler.Children.Add(tick);
                    
                    if (x % RULER_MAJOR_TICK_INTERVAL == 0)
                    {
                        TextBlock label = new TextBlock
                        {
                            Text = x.ToString(),
                            FontSize = 8,
                            Foreground = Brushes.Black
                        };
                        Canvas.SetLeft(label, screenX + 2);
                        Canvas.SetTop(label, 5);
                        TopRuler.Children.Add(label);
                    }
                }
            }
            
            // Draw left ruler
            for (double y = 0; y <= CANVAS_SIZE; y += RULER_SMALLEST_TICK_INTERVAL)
            {
                double screenY = (y * zoom) - offsetY;
                if (screenY >= 0 && screenY <= LeftRuler.ActualHeight)
                {
                    Line tick = new Line
                    {
                        X1 = y % RULER_MAJOR_TICK_INTERVAL == 0 ? 5 : (y % RULER_MINOR_TICK_INTERVAL == 0 ? 10 : 15),
                        Y1 = screenY,
                        X2 = 25,
                        Y2 = screenY,
                        Stroke = Brushes.Black,
                        StrokeThickness = 0.5
                    };
                    LeftRuler.Children.Add(tick);
                    
                    if (y % RULER_MAJOR_TICK_INTERVAL == 0)
                    {
                        TextBlock label = new TextBlock
                        {
                            Text = y.ToString(),
                            FontSize = 8,
                            Foreground = Brushes.Black,
                            RenderTransform = new RotateTransform(-90)
                        };
                        Canvas.SetLeft(label, 8);
                        Canvas.SetTop(label, screenY - 2);
                        LeftRuler.Children.Add(label);
                    }
                }
            }
        }

        private System.Windows.Point SnapToGrid(System.Windows.Point point)
        {
            if (!_snapToGrid) return point;
            
            // Get actual guide positions instead of stored variables to avoid rounding inconsistencies
            double actualOffsetX = GridOffsetXGuide != null ? Canvas.GetLeft(GridOffsetXGuide) : _gridOffsetX;
            double actualOffsetY = GridOffsetYGuide != null ? Canvas.GetTop(GridOffsetYGuide) : _gridOffsetY;
            
            // Calculate nearest grid intersection considering actual offset positions
            double snappedX = Math.Round((point.X - actualOffsetX) / _gridWidth) * _gridWidth + actualOffsetX;
            double snappedY = Math.Round((point.Y - actualOffsetY) / _gridHeight) * _gridHeight + actualOffsetY;
            
            return new System.Windows.Point(snappedX, snappedY);
        }

        #region Event Handlers

        private void CanvasScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            UpdateRulers();
            UpdateStatusBar();
            
            // Update pixel grid when scrolling for better performance
            DrawPixelGrid();
        }

        private void CanvasScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                double newZoom = StepZoomLevel(_zoomFactor, zoomIn: e.Delta > 0);
                if (Math.Abs(newZoom - _zoomFactor) < 0.0001)
                {
                    e.Handled = true;
                    return;
                }

                _zoomFactor = newZoom;
                _scaleTransform.ScaleX = _zoomFactor;
                _scaleTransform.ScaleY = _zoomFactor;
                
                // Update the container size so ScrollViewer knows the new content size
                UpdateZoomContainerSize();
                
                // Update grid and guides with new zoom-independent thickness
                UpdateGridGuidePositions();
                DrawGrid();
                DrawPixelGrid();
                
                // Update selection styling for new zoom level
                UpdateSelectionStyling();
                UpdatePixelRectPreviewStyling();
                UpdateHandleScaling();
                UpdateSelectionHandles();
                UpdateSpriteCanvasHandles();
                UpdateBoundaryMirrorZoomStyling();
                foreach (var item in _islandPreviews)
                    StyleIslandOverlay(item);
                
                UpdateStatusBar();
                UpdateRulers();
                e.Handled = true;
            }
        }

        /// <summary>
        /// Steps zoom with adaptive size: 5% under 200%, 25% to 500%, 50% above.
        /// Always snaps to a clean percentage grid so 100% stays exact.
        /// </summary>
        private static double StepZoomLevel(double current, bool zoomIn)
        {
            // When zooming out, use the finer step of the zone we're entering
            double step = zoomIn
                ? GetZoomStep(current)
                : GetZoomStep(Math.Max(MIN_ZOOM, current - 1e-6));

            double snapped = Math.Round(current / step) * step;
            double next = zoomIn ? snapped + step : snapped - step;
            next = Math.Clamp(next, MIN_ZOOM, MAX_ZOOM);

            double destStep = zoomIn
                ? GetZoomStep(next)
                : GetZoomStep(Math.Max(MIN_ZOOM, next));
            return Math.Round(next / destStep) * destStep;
        }

        private static double GetZoomStep(double zoom)
        {
            if (zoom < ZoomFineUntil)
                return ZoomStepFine;
            if (zoom < ZoomMediumUntil)
                return ZoomStepMedium;
            return ZoomStepCoarse;
        }

        private void CanvasScrollViewer_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.MiddleButton == MouseButtonState.Pressed)
            {
                _isPanning = true;
                _panStartPoint = e.GetPosition(CanvasScrollViewer);
                _panStartHorizontalOffset = CanvasScrollViewer.HorizontalOffset;
                _panStartVerticalOffset = CanvasScrollViewer.VerticalOffset;
                CanvasScrollViewer.Cursor = Cursors.SizeAll;
                CanvasScrollViewer.CaptureMouse();
                e.Handled = true;
            }
        }

        private void CanvasScrollViewer_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            // Keep loupe tracking while the cursor is anywhere over the scroll view
            if (LoupeHost != null && LoupeHost.Visibility == Visibility.Visible && !_isPanning)
            {
                var canvasPos = e.GetPosition(SpriteCanvas);
                CoordinatesText.Text = $"X: {canvasPos.X:F0}, Y: {canvasPos.Y:F0}";
                UpdateLoupeView(canvasPos);
            }

            if (_isPanning && e.MiddleButton == MouseButtonState.Pressed)
            {
                System.Windows.Point currentPoint = e.GetPosition(CanvasScrollViewer);
                double deltaX = currentPoint.X - _panStartPoint.X;
                double deltaY = currentPoint.Y - _panStartPoint.Y;
                
                // Inverted pan - feels like grabbing and dragging the canvas
                CanvasScrollViewer.ScrollToHorizontalOffset(_panStartHorizontalOffset + deltaX);
                CanvasScrollViewer.ScrollToVerticalOffset(_panStartVerticalOffset + deltaY);
                e.Handled = true;
            }
        }

        private void CanvasScrollViewer_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.MiddleButton == MouseButtonState.Released && _isPanning)
            {
                _isPanning = false;
                CanvasScrollViewer.Cursor = Cursors.Arrow;
                CanvasScrollViewer.ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        private void SpriteCanvas_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat) &&
                e.Data.GetData(SpriteStudioDragDrop.DataFormat) is SpriteDragData spriteData &&
                spriteData.Image is BitmapSource spriteImage)
            {
                System.Windows.Point dropPosition = SnapToGrid(e.GetPosition(SpriteCanvas));
                AddSpriteToCanvas(spriteImage, dropPosition, spriteData.SourcePath ?? spriteData.DisplayName);
                e.Handled = true;
                return;
            }

            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                
                // Get mouse position relative to canvas and snap to grid
                System.Windows.Point mousePosition = e.GetPosition(SpriteCanvas);
                System.Windows.Point dropPosition = SnapToGrid(mousePosition);
                
                foreach (string file in files)
                {
                    try
                    {
                        // Check if this is a PNG file and if there's a corresponding .txt file
                        if (System.IO.Path.GetExtension(file).ToLower() == ".png")
                        {
                            string txtFile = System.IO.Path.ChangeExtension(file, ".txt");
                            if (System.IO.File.Exists(txtFile))
                            {
                                // Try to parse the sprite sheet and ask for confirmation
                                var spriteSheetData = ParseSpriteSheetFile(txtFile);
                                if (spriteSheetData != null && spriteSheetData.Count > 0)
                                {
                                    // Show confirmation dialog
                                    var result = MessageBox.Show(
                                        $"Found sprite sheet data with {spriteSheetData.Count} frames.\n\n" +
                                        $"Do you want to slice this image into individual sprites?\n\n" +
                                        $"Each sprite will be standardized to 32x32 or a multiple of 32 based on its size.",
                                        "Sprite Sheet Detected",
                                        MessageBoxButton.YesNo,
                                        MessageBoxImage.Question);
                                    
                                    if (result == MessageBoxResult.Yes)
                                    {
                                        // Process sprite sheet slicing
                                        ProcessSpriteSheetSlicing(file, spriteSheetData, dropPosition);
                                        continue; // Skip normal processing
                                    }
                                }
                            }
                        }
                        
                        using var image = ImageSharpConverter.LoadImage(file);

                        // Multi-frame PNG (APNG): offer to extract each frame onto the canvas
                        if (image.Frames.Count > 1)
                        {
                            var extract = MessageBox.Show(
                                $"This PNG has {image.Frames.Count} animation frames (APNG).\n\n" +
                                $"Extract each frame onto the canvas?" +
                                (_isAnimationTimelineEnabled
                                    ? "\n\nFrames will also be added to the Animation Timeline."
                                    : string.Empty),
                                "APNG Detected",
                                MessageBoxButton.YesNo,
                                MessageBoxImage.Question);

                            if (extract == MessageBoxResult.Yes)
                            {
                                dropPosition = ProcessApngFrameExtraction(image, file, dropPosition);
                                continue;
                            }
                        }

                        // Normal processing for single-frame files or when user declines extraction
                        AddSpriteToCanvas(image, dropPosition, file);
                        
                        // Move to next position using the actual image width
                        dropPosition.X += image.Width;
                        
                        // Wrap to next row if we exceed canvas width
                        if (dropPosition.X >= CANVAS_SIZE)
                        {
                            dropPosition.X = 0;
                            dropPosition.Y += _gridHeight;
                        }
                    }
                    catch
                    {
                        // Skip invalid files - ImageSharp will handle format validation
                    }
                }
            }
        }

        private void SpriteCanvas_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(SpriteStudioDragDrop.DataFormat) || e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }


        private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
        {
            System.Windows.Point mousePos = e.GetPosition(SpriteCanvas);
            
            // Update coordinates display
            CoordinatesText.Text = $"X: {mousePos.X:F0}, Y: {mousePos.Y:F0}";
            UpdateLoupeView(mousePos);
            
            // Boundary mirror: consume clicks on overlay when active
            if (_isBoundaryMirrorMode)
            {
                var src = e.Source as FrameworkElement;
                if (src == _boundaryMirrorVertex1 || src == _boundaryMirrorVertex2 || src == _boundaryMirrorDirectionArrow || src == _boundaryMirrorSliceButton || src == _boundaryMirrorMirrorButton)
                {
                    e.Handled = true;
                    return;
                }
                // If clicking on an image, select it for boundary mirror
                var clicked = e.Source as UIElement;
                if (clicked is System.Windows.Controls.Image img)
                {
                    SelectSpriteForBoundaryMirror(img);
                    e.Handled = true;
                    return;
                }
            }

            // Check if clicking on a selection handle first
            if (IsClickingOnHandle(e.Source) || IsClickingOnSpriteCanvasHandle(e.Source))
            {
                return; // Let the handle handle the event
            }

            if (HandleIslandOverlayMouseDown(e)) return;
            
            // Handle different interaction modes
            if (HandleBrushModeMouseDown(mousePos)) return;
            if (HandleEyedropperModeMouseDown(e, mousePos)) return;
            if (HandleTimelinePickMouseDown(e, mousePos)) return;
            if (HandleCompositionPickMouseDown(e, mousePos)) return;
            if (HandleOnionSkinPickMouseDown(e, mousePos)) return;
            if (HandleContentPivotPickMouseDown(e, mousePos)) return;
            if (HandleMagicWandModeMouseDown(e, mousePos)) return;
            if (HandlePixelRectSelectMouseDown(e, mousePos)) return;
            if (HandleSelectionModeMouseDown(e, mousePos)) return;
            
            HandleElementDragOrSelect(e, mousePos);
        }

        /// <summary>
        /// Handles mouse down in brush mode for pixel art editing
        /// </summary>
        private bool HandleBrushModeMouseDown(System.Windows.Point mousePos)
        {
            if (_brushMode)
            {
                ApplyBrush(mousePos);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Handles mouse down in eyedropper mode for sampling pixel colors
        /// </summary>
        private bool HandleEyedropperModeMouseDown(MouseButtonEventArgs e, System.Windows.Point mousePos)
        {
            if (!_isEyedropperMode) return false;

            // Find the sprite that was clicked on
            var clickedSprite = FindSpriteAtPosition(mousePos);
            if (clickedSprite != null)
            {
                // Convert mouse position to sprite-relative coordinates
                var spriteBounds = GetElementBounds(clickedSprite);
                var spriteRelativePos = new System.Windows.Point(
                    mousePos.X - spriteBounds.X,
                    mousePos.Y - spriteBounds.Y
                );
                
                // Sample the color at the clicked pixel
                var sampledColor = SamplePixelColor(clickedSprite, spriteRelativePos);
                
                if (sampledColor.HasValue)
                {
                    // Update the brush color picker
                    BrushColorPicker.SelectedColor = sampledColor.Value;
                    
                    // Exit eyedropper mode after sampling
                    ExitEyedropperMode();
                    
                    ShowNotification($"🎨 Sampled color: R:{sampledColor.Value.R} G:{sampledColor.Value.G} B:{sampledColor.Value.B}");
                }
                else
                {
                    ShowNotification("⚠️ Could not sample color from this pixel");
                }
                
                return true;
            }
            else
            {
                ShowNotification("⚠️ Please click on a sprite to sample its color");
                return true;
            }
        }

        /// <summary>
        /// Samples the color of a pixel at the specified position in a sprite
        /// </summary>
        private System.Windows.Media.Color? SamplePixelColor(System.Windows.Controls.Image sprite, System.Windows.Point spriteRelativePos)
        {
            try
            {
                using var imageSharp = ImageSharpConverter.FromBitmapSource((BitmapSource)sprite.Source);
                if (imageSharp == null) return null;
                
                int x = (int)spriteRelativePos.X;
                int y = (int)spriteRelativePos.Y;
                
                // Bounds check
                if (x < 0 || x >= imageSharp.Width || y < 0 || y >= imageSharp.Height)
                    return null;
                
                // Get the pixel color
                var pixel = imageSharp[x, y];
                
                // Convert ImageSharp color to WPF color
                return System.Windows.Media.Color.FromArgb(
                    pixel.A,
                    pixel.R,
                    pixel.G,
                    pixel.B);
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ Error sampling color: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Handles mouse down in magic wand mode for selecting similar pixels
        /// </summary>
        /// <summary>
        /// Starts Ctrl+drag of an existing pixel mask selection (Magic Wand or Pixel Rect).
        /// Moves every sprite that currently has a pixel selection, same as Ctrl+Arrow.
        /// </summary>
        private bool TryBeginPixelSelectionDrag(System.Windows.Point mousePos)
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || !HasPixelMaskSelection())
                return false;

            var selectionBounds = GetPixelMaskSelectionBounds();
            if (selectionBounds.IsEmpty || !selectionBounds.Contains(mousePos))
                return false;

            // Primary overlay drives mouse tracking; prefer the last wand/rect target
            var primary = _selectedSpriteForMagicWand;
            if (primary == null ||
                !_pixelSelectionMasks.TryGetValue(primary, out var primaryMask) ||
                primaryMask.Count == 0 ||
                !_freeFormOverlaysBySprite.ContainsKey(primary))
            {
                primary = _pixelSelectionMasks
                    .Where(kv => kv.Value.Count > 0 && _freeFormOverlaysBySprite.ContainsKey(kv.Key))
                    .Select(kv => kv.Key)
                    .FirstOrDefault();
            }

            if (primary == null || !_freeFormOverlaysBySprite.TryGetValue(primary, out var dragOverlay))
                return false;

            _selectedSpriteForMagicWand = primary;
            _isDraggingMagicWandSelection = true;
            _selectedPixels = _pixelSelectionMasks.TryGetValue(primary, out var dragMask)
                ? dragMask.ToHashSet()
                : new HashSet<System.Windows.Point>();

            _pixelDragOriginalOverlayPositions.Clear();
            foreach (var kv in _pixelSelectionMasks)
            {
                if (kv.Value.Count == 0)
                    continue;
                if (!_freeFormOverlaysBySprite.TryGetValue(kv.Key, out var overlay))
                    continue;
                _pixelDragOriginalOverlayPositions[kv.Key] = new System.Windows.Point(
                    Canvas.GetLeft(overlay),
                    Canvas.GetTop(overlay));
            }

            _magicWandDragOffset = new System.Windows.Point(
                mousePos.X - Canvas.GetLeft(dragOverlay),
                mousePos.Y - Canvas.GetTop(dragOverlay));
            _originalMagicWandPosition = _pixelDragOriginalOverlayPositions[primary];
            SpriteCanvas.CaptureMouse();

            int count = _pixelDragOriginalOverlayPositions.Count;
            ShowNotification(count > 1
                ? $"Dragging pixel selection on {count} sprites (Ctrl+drag)"
                : "Dragging pixel selection (Ctrl+drag)");
            return true;
        }

        private bool HandleMagicWandModeMouseDown(MouseButtonEventArgs e, System.Windows.Point mousePos)
        {
            if (!_isMagicWandMode) return false;

            if (TryBeginPixelSelectionDrag(mousePos))
                return true;

            // Find the sprite that was clicked on
            var clickedSprite = FindSpriteAtPosition(mousePos);
            if (clickedSprite != null)
            {
                _selectedSpriteForMagicWand = clickedSprite;
                
                var spriteBounds = GetElementBounds(clickedSprite);
                var spriteRelativePos = new System.Windows.Point(
                    mousePos.X - spriteBounds.X,
                    mousePos.Y - spriteBounds.Y);

                ApplyMagicWandToTargets(clickedSprite, spriteRelativePos, Keyboard.Modifiers);
                return true;
            }
            else
            {
                ShowNotification("⚠️ Please click on a sprite to use the magic wand");
                return true;
            }
        }

        /// <summary>
        /// True for real sprite images on the canvas (listed in the sprite list), not UI overlays.
        /// </summary>
        private bool IsActualSpriteImage(System.Windows.Controls.Image image)
        {
            if (image == null)
                return false;
            if (image.Tag as string == OnionSkinTag)
                return false;
            if (image == _wandHoverPreviewOverlay)
                return false;
            if (_freeFormOverlaysBySprite.ContainsValue(image))
                return false;
            return FindSpriteItemByImage(image) != null;
        }

        private bool IsSpriteVisibleOnCanvas(System.Windows.Controls.Image image)
        {
            var item = FindSpriteItemByImage(image);
            return item == null || item.IsVisible;
        }

        private bool IsInteractableSpriteImage(System.Windows.Controls.Image image) =>
            IsActualSpriteImage(image) && IsSpriteVisibleOnCanvas(image);

        /// <summary>
        /// Finds a sprite at the given mouse position
        /// </summary>
        private System.Windows.Controls.Image FindSpriteAtPosition(System.Windows.Point mousePos)
        {
            System.Windows.Controls.Image topHit = null;
            int topZ = int.MinValue;

            foreach (UIElement child in SpriteCanvas.Children)
            {
                if (child is not System.Windows.Controls.Image image || !IsInteractableSpriteImage(image))
                    continue;

                var bounds = GetElementBounds(image);
                if (!bounds.Contains(mousePos))
                    continue;

                int z = Panel.GetZIndex(child);
                if (z >= topZ)
                {
                    topZ = z;
                    topHit = image;
                }
            }
            return topHit;
        }

        private static (int x, int y) ToPixelCoordinates(BitmapSource source, Rect spriteBounds, System.Windows.Point spriteRelativePos)
        {
            if (spriteBounds.Width <= 0 || spriteBounds.Height <= 0)
                return (0, 0);

            int x = (int)(spriteRelativePos.X * source.PixelWidth / spriteBounds.Width);
            int y = (int)(spriteRelativePos.Y * source.PixelHeight / spriteBounds.Height);
            x = Math.Clamp(x, 0, Math.Max(0, source.PixelWidth - 1));
            y = Math.Clamp(y, 0, Math.Max(0, source.PixelHeight - 1));
            return (x, y);
        }

        private List<System.Windows.Controls.Image> GetMagicWandTargetSprites(System.Windows.Controls.Image clickedSprite)
        {
            var selectedImages = _selectedElements
                .OfType<System.Windows.Controls.Image>()
                .Where(IsInteractableSpriteImage)
                .ToList();
            if (selectedImages.Count > 1 && selectedImages.Contains(clickedSprite))
                return selectedImages;
            return new List<System.Windows.Controls.Image> { clickedSprite };
        }

        private void ApplyMagicWandToTargets(
            System.Windows.Controls.Image clickedSprite,
            System.Windows.Point spriteRelativePos,
            ModifierKeys modifiers)
        {
            if (clickedSprite.Source is not BitmapSource clickedBitmap)
                return;

            var spriteBounds = GetElementBounds(clickedSprite);
            var (seedX, seedY) = ToPixelCoordinates(clickedBitmap, spriteBounds, spriteRelativePos);

            using var clickedImage = ImageSharpConverter.FromBitmapSource(clickedBitmap);
            if (clickedImage == null)
                return;

            var seedColor = clickedImage[seedX, seedY];
            int tolerance = _magicWandOptionsPanel?.Tolerance ?? 0;
            bool contiguous = _magicWandOptionsPanel?.ContiguousOnly ?? true;
            bool sampleAlpha = _magicWandOptionsPanel?.SampleAlpha ?? false;

            var targets = GetMagicWandTargetSprites(clickedSprite);
            if (!modifiers.HasFlag(ModifierKeys.Shift) && !modifiers.HasFlag(ModifierKeys.Alt))
                _pixelSelectionMasks.Clear();

            int totalAdded = 0;

            foreach (var sprite in targets)
            {
                PixelSelectionMask newMask;
                if (sprite == clickedSprite)
                {
                    newMask = PerformFloodFillSelection(sprite, spriteRelativePos);
                }
                else
                {
                    if (sprite.Source is not BitmapSource targetBitmap)
                        continue;

                    using var targetImage = ImageSharpConverter.FromBitmapSource(targetBitmap);
                    if (targetImage == null)
                        continue;

                    int targetSeedX = (int)(seedX * (double)targetBitmap.PixelWidth / clickedBitmap.PixelWidth);
                    int targetSeedY = (int)(seedY * (double)targetBitmap.PixelHeight / clickedBitmap.PixelHeight);
                    targetSeedX = Math.Clamp(targetSeedX, 0, Math.Max(0, targetBitmap.PixelWidth - 1));
                    targetSeedY = Math.Clamp(targetSeedY, 0, Math.Max(0, targetBitmap.PixelHeight - 1));

                    newMask = PixelSelectionMask.FromSeedColor(
                        targetImage, seedColor, tolerance, contiguous, sampleAlpha, targetSeedX, targetSeedY);
                }

                if (newMask == null || newMask.Count == 0)
                    continue;

                ApplyPixelSelectionMaskForSprite(sprite, newMask, modifiers);
                EnsureSpriteActiveForPixelMask(sprite);
                totalAdded += newMask.Count;
            }

            if (totalAdded > 0)
            {
                SyncSelectedPixelsFromPrimary();
                RefreshAllFreeFormOverlays();
                UpdateSelectionSizeDisplay();
                ShowNotification($"✅ Selected {GetTotalPixelMaskCount()} pixels across {_pixelSelectionMasks.Count} sprite(s)");
            }
            else
            {
                ShowNotification("⚠️ No pixels selected - try clicking on a different area");
            }
        }

        private void ApplyPixelSelectionMaskForSprite(
            System.Windows.Controls.Image sprite,
            PixelSelectionMask newMask,
            ModifierKeys modifiers)
        {
            if (_pixelSelectionMasks.TryGetValue(sprite, out var existing) &&
                existing.Width == newMask.Width &&
                existing.Height == newMask.Height)
            {
                if (modifiers.HasFlag(ModifierKeys.Shift))
                    existing.Union(newMask);
                else if (modifiers.HasFlag(ModifierKeys.Alt))
                    existing.Subtract(newMask);
                else
                    _pixelSelectionMasks[sprite] = newMask;
            }
            else if (modifiers.HasFlag(ModifierKeys.Alt))
            {
                if (_pixelSelectionMasks.TryGetValue(sprite, out var current) &&
                    current.Width == newMask.Width &&
                    current.Height == newMask.Height)
                    current.Subtract(newMask);
                else
                    _pixelSelectionMasks.Remove(sprite);
            }
            else
            {
                _pixelSelectionMasks[sprite] = newMask;
            }

            if (_pixelSelectionMasks.TryGetValue(sprite, out var final) && final.Count == 0)
                _pixelSelectionMasks.Remove(sprite);
        }

        private int GetTotalPixelMaskCount() =>
            _pixelSelectionMasks.Values.Sum(m => m.Count);

        private void SyncSelectedPixelsFromPrimary()
        {
            _selectedPixels.Clear();
            if (_selectedSpriteForMagicWand != null &&
                _pixelSelectionMasks.TryGetValue(_selectedSpriteForMagicWand, out var mask))
                _selectedPixels = mask.ToHashSet();
        }

        private bool HasPixelMaskSelection() => _pixelSelectionMasks.Values.Any(m => m.Count > 0);

        private Rect GetPixelMaskSelectionBounds()
        {
            Rect union = Rect.Empty;
            foreach (var kv in _pixelSelectionMasks)
            {
                if (kv.Value.Count == 0)
                    continue;

                var spriteBounds = GetElementBounds(kv.Key);
                var maskBounds = kv.Value.GetBounds();
                if (maskBounds.IsEmpty)
                    continue;

                var canvasRect = new Rect(
                    spriteBounds.X + maskBounds.X,
                    spriteBounds.Y + maskBounds.Y,
                    maskBounds.Width,
                    maskBounds.Height);

                union = union.IsEmpty ? canvasRect : Rect.Union(union, canvasRect);
            }
            return union;
        }

        /// <summary>
        /// Selects pixels in a sprite using magic wand options (flood fill or global color match).
        /// </summary>
        private PixelSelectionMask PerformFloodFillSelection(System.Windows.Controls.Image sprite, System.Windows.Point startPos)
        {
            try
            {
                if (sprite.Source is not BitmapSource bitmapSource)
                    return null;

                using var imageSharp = ImageSharpConverter.FromBitmapSource(bitmapSource);
                if (imageSharp == null)
                    return null;

                var spriteBounds = GetElementBounds(sprite);
                var (seedX, seedY) = ToPixelCoordinates(bitmapSource, spriteBounds, startPos);

                int tolerance = _magicWandOptionsPanel?.Tolerance ?? 0;
                bool contiguous = _magicWandOptionsPanel?.ContiguousOnly ?? true;
                bool sampleAlpha = _magicWandOptionsPanel?.SampleAlpha ?? false;

                return PixelSelectionMask.FromFloodFill(
                    imageSharp, seedX, seedY, tolerance, contiguous, sampleAlpha);
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ Error selecting pixels: {ex.Message}");
                return null;
            }
        }
        
        private void EnsureSpriteActiveForPixelMask(System.Windows.Controls.Image sprite)
        {
            if (sprite == null)
                return;
            if (!_selectedElements.Contains(sprite))
                AddToSelection(sprite);
            _selectedSpriteForMagicWand = sprite;
        }

        private void ClearPixelMaskSelectionOnly()
        {
            _pixelSelectionMasks.Clear();
            _selectedPixels.Clear();
            ClearFreeFormSelection();
            ClearWandHoverPreview();
            UpdateSelectionSizeDisplay();
        }

        private static WriteableBitmap CreateMaskOverlayBitmap(PixelSelectionMask mask, byte r, byte g, byte b, byte a)
        {
            int w = mask.Width;
            int h = mask.Height;
            var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
            int stride = w * 4;
            var pixels = new byte[stride * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (!mask[x, y])
                    continue;
                int i = y * stride + x * 4;
                pixels[i] = b;
                pixels[i + 1] = g;
                pixels[i + 2] = r;
                pixels[i + 3] = a;
            }
            wb.WritePixels(new Int32Rect(0, 0, w, h), pixels, stride, 0);
            return wb;
        }

        private void PlaceMaskOverlayOnCanvas(
            System.Windows.Controls.Image sprite,
            WriteableBitmap overlayBitmap,
            Dictionary<System.Windows.Controls.Image, System.Windows.Controls.Image> targetDict)
        {
            if (targetDict.TryGetValue(sprite, out var existing))
            {
                SpriteCanvas.Children.Remove(existing);
                targetDict.Remove(sprite);
            }

            if (overlayBitmap == null)
                return;

            var spriteBounds = GetElementBounds(sprite);
            var overlay = new System.Windows.Controls.Image
            {
                Source = overlayBitmap,
                IsHitTestVisible = false,
                Stretch = Stretch.Fill,
                Width = spriteBounds.Width,
                Height = spriteBounds.Height
            };
            Canvas.SetLeft(overlay, spriteBounds.X);
            Canvas.SetTop(overlay, spriteBounds.Y);
            SpriteCanvas.Children.Add(overlay);
            Panel.SetZIndex(overlay, 1001);
            targetDict[sprite] = overlay;

            if (_selectionRectangle != null)
                _selectionRectangle.Visibility = Visibility.Collapsed;
        }

        private void RefreshFreeFormOverlayForSprite(System.Windows.Controls.Image sprite, PixelSelectionMask mask)
        {
            if (mask == null || mask.Count == 0)
            {
                if (_freeFormOverlaysBySprite.TryGetValue(sprite, out var existing))
                {
                    SpriteCanvas.Children.Remove(existing);
                    _freeFormOverlaysBySprite.Remove(sprite);
                }
                return;
            }

            var bitmap = CreateMaskOverlayBitmap(mask, 0, 255, 0, 100);
            PlaceMaskOverlayOnCanvas(sprite, bitmap, _freeFormOverlaysBySprite);
        }

        private void RefreshAllFreeFormOverlays()
        {
            ClearFreeFormSelection();
            foreach (var kv in _pixelSelectionMasks)
            {
                if (kv.Value.Count > 0)
                    RefreshFreeFormOverlayForSprite(kv.Key, kv.Value);
            }
        }

        private void ClearFreeFormSelection()
        {
            foreach (var overlay in _freeFormOverlaysBySprite.Values)
                SpriteCanvas.Children.Remove(overlay);
            _freeFormOverlaysBySprite.Clear();
            ClearPixelRectPreview();
        }

        private void ClearWandHoverPreview()
        {
            if (_wandHoverPreviewOverlay != null)
            {
                SpriteCanvas.Children.Remove(_wandHoverPreviewOverlay);
                _wandHoverPreviewOverlay = null;
            }
            _wandHoverPreviewSprite = null;
        }

        private void UpdateMagicWandHoverPreview(System.Windows.Point mousePos)
        {
            if (!_isMagicWandMode || _isDraggingMagicWandSelection)
            {
                ClearWandHoverPreview();
                return;
            }

            var sprite = FindSpriteAtPosition(mousePos);
            if (sprite == null || sprite.Source is not BitmapSource bitmapSource)
            {
                ClearWandHoverPreview();
                return;
            }

            var spriteBounds = GetElementBounds(sprite);
            var relative = new System.Windows.Point(mousePos.X - spriteBounds.X, mousePos.Y - spriteBounds.Y);
            var previewMask = PerformFloodFillSelection(sprite, relative);
            if (previewMask == null || previewMask.Count == 0)
            {
                ClearWandHoverPreview();
                return;
            }

            if (_wandHoverPreviewSprite == sprite && _wandHoverPreviewOverlay != null)
            {
                var hoverBitmap = CreateMaskOverlayBitmap(previewMask, 0, 220, 255, 90);
                _wandHoverPreviewOverlay.Source = hoverBitmap;
                var bounds = GetElementBounds(sprite);
                Canvas.SetLeft(_wandHoverPreviewOverlay, bounds.X);
                Canvas.SetTop(_wandHoverPreviewOverlay, bounds.Y);
                _wandHoverPreviewOverlay.Width = bounds.Width;
                _wandHoverPreviewOverlay.Height = bounds.Height;
                return;
            }

            ClearWandHoverPreview();
            var previewBitmap = CreateMaskOverlayBitmap(previewMask, 0, 220, 255, 90);
            var bounds2 = GetElementBounds(sprite);
            _wandHoverPreviewOverlay = new System.Windows.Controls.Image
            {
                Source = previewBitmap,
                IsHitTestVisible = false,
                Stretch = Stretch.Fill,
                Width = bounds2.Width,
                Height = bounds2.Height
            };
            Canvas.SetLeft(_wandHoverPreviewOverlay, bounds2.X);
            Canvas.SetTop(_wandHoverPreviewOverlay, bounds2.Y);
            SpriteCanvas.Children.Add(_wandHoverPreviewOverlay);
            Panel.SetZIndex(_wandHoverPreviewOverlay, 1002);
            _wandHoverPreviewSprite = sprite;
        }

        private void SelectAllOpaqueOnActiveSprites()
        {
            var targets = _selectedElements.OfType<System.Windows.Controls.Image>().Where(IsInteractableSpriteImage).ToList();
            if (targets.Count == 0 && _selectedSpriteForMagicWand != null && IsInteractableSpriteImage(_selectedSpriteForMagicWand))
                targets.Add(_selectedSpriteForMagicWand);
            if (targets.Count == 0)
            {
                ShowNotification("⚠️ Select a sprite first");
                return;
            }

            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
                _pixelSelectionMasks.Clear();

            foreach (var sprite in targets)
            {
                if (sprite.Source is not BitmapSource bs)
                    continue;
                using var image = ImageSharpConverter.FromBitmapSource(bs);
                if (image == null)
                    continue;
                var mask = PixelSelectionMask.AllOpaque(image);
                if (mask.Count == 0)
                    continue;
                ApplyPixelSelectionMaskForSprite(sprite, mask, Keyboard.Modifiers);
                EnsureSpriteActiveForPixelMask(sprite);
            }

            SyncSelectedPixelsFromPrimary();
            RefreshAllFreeFormOverlays();
            UpdateSelectionSizeDisplay();
            ShowNotification($"✅ Selected opaque pixels on {targets.Count} sprite(s)");
        }

        private static BitmapSource ApplyMaskClearToBitmap(BitmapSource source, PixelSelectionMask mask)
        {
            using var image = ImageSharpConverter.FromBitmapSource(source);
            if (image == null)
                return source;

            using var output = image.Clone();
            for (int y = 0; y < output.Height; y++)
            for (int x = 0; x < output.Width; x++)
            {
                if (mask[x, y])
                    output[x, y] = new Rgba32(0, 0, 0, 0);
            }
            return ImageSharpConverter.ToBitmapSource(output);
        }

        private void DeleteMaskedPixels()
        {
            var sprites = new List<System.Windows.Controls.Image>();
            var oldSources = new List<BitmapSource>();
            var newSources = new List<BitmapSource>();

            foreach (var kv in _pixelSelectionMasks.ToList())
            {
                if (kv.Value.Count == 0)
                    continue;
                if (kv.Key.Source is not BitmapSource oldSrc)
                    continue;

                var newSrc = ApplyMaskClearToBitmap(oldSrc, kv.Value);
                if (ReferenceEquals(oldSrc, newSrc))
                    continue;

                sprites.Add(kv.Key);
                oldSources.Add(oldSrc);
                newSources.Add(newSrc);
            }

            if (sprites.Count == 0)
            {
                ShowNotification("⚠️ No pixel selection to clear");
                return;
            }

            foreach (var sprite in sprites)
            {
                int i = sprites.IndexOf(sprite);
                sprite.Source = newSources[i];
                UpdateSpriteItemFromCanvas(sprite);
            }

            var command = new ClearMaskedPixelsCommand(sprites, oldSources, newSources, this);
            _undoRedoManager.AddCommand(command);

            ClearPixelMaskSelectionOnly();
            ShowNotification($"🗑️ Cleared pixels on {sprites.Count} sprite(s)");
        }

        private bool HandlePixelRectSelectMouseDown(MouseButtonEventArgs e, System.Windows.Point mousePos)
        {
            if (!_isPixelRectSelectMode)
                return false;

            // Ctrl+drag existing pixel selection (same as Magic Wand)
            if (TryBeginPixelSelectionDrag(mousePos))
                return true;

            ClearWandHoverPreview();
            var sprite = FindSpriteAtPosition(mousePos);
            if (sprite == null)
            {
                ShowNotification("⚠️ Click on a sprite to use pixel rectangle select");
                return true;
            }

            _pixelRectSprite = sprite;
            _selectedSpriteForMagicWand = sprite;
            _pixelRectStartCanvas = mousePos;
            _isDrawingPixelRect = true;

            ClearPixelRectPreview();
            _pixelRectPreviewRect = new System.Windows.Shapes.Rectangle
            {
                Stroke = Brushes.DeepSkyBlue,
                Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 0, 180, 255)),
                IsHitTestVisible = false
            };
            UpdatePixelRectPreviewStyling();
            Canvas.SetLeft(_pixelRectPreviewRect, mousePos.X);
            Canvas.SetTop(_pixelRectPreviewRect, mousePos.Y);
            SpriteCanvas.Children.Add(_pixelRectPreviewRect);
            Panel.SetZIndex(_pixelRectPreviewRect, 1002);
            SpriteCanvas.CaptureMouse();
            return true;
        }

        private void ClearPixelRectPreview()
        {
            if (_pixelRectPreviewRect != null)
            {
                SpriteCanvas.Children.Remove(_pixelRectPreviewRect);
                _pixelRectPreviewRect = null;
            }
        }

        private bool HandlePixelRectDrawing(System.Windows.Point mousePos)
        {
            if (!_isDrawingPixelRect || _pixelRectPreviewRect == null)
                return false;

            double left = Math.Min(_pixelRectStartCanvas.X, mousePos.X);
            double top = Math.Min(_pixelRectStartCanvas.Y, mousePos.Y);
            double width = Math.Abs(mousePos.X - _pixelRectStartCanvas.X);
            double height = Math.Abs(mousePos.Y - _pixelRectStartCanvas.Y);
            Canvas.SetLeft(_pixelRectPreviewRect, left);
            Canvas.SetTop(_pixelRectPreviewRect, top);
            _pixelRectPreviewRect.Width = width;
            _pixelRectPreviewRect.Height = height;
            return true;
        }

        private void CompletePixelRectSelection(System.Windows.Point mousePos)
        {
            if (!_isDrawingPixelRect || _pixelRectSprite == null)
                return;

            _isDrawingPixelRect = false;
            ClearPixelRectPreview();
            SpriteCanvas.ReleaseMouseCapture();

            if (_pixelRectSprite.Source is not BitmapSource bitmapSource)
                return;

            var spriteBounds = GetElementBounds(_pixelRectSprite);
            var startRel = new System.Windows.Point(_pixelRectStartCanvas.X - spriteBounds.X, _pixelRectStartCanvas.Y - spriteBounds.Y);
            var endRel = new System.Windows.Point(mousePos.X - spriteBounds.X, mousePos.Y - spriteBounds.Y);
            var (x1, y1) = ToPixelCoordinates(bitmapSource, spriteBounds, startRel);
            var (x2, y2) = ToPixelCoordinates(bitmapSource, spriteBounds, endRel);

            int left = Math.Min(x1, x2);
            int top = Math.Min(y1, y2);
            int right = Math.Max(x1, x2);
            int bottom = Math.Max(y1, y2);
            int width = right - left + 1;
            int height = bottom - top + 1;

            var newMask = PixelSelectionMask.FromRectangle(left, top, width, height, bitmapSource.PixelWidth, bitmapSource.PixelHeight);
            if (newMask.Count == 0)
            {
                ShowNotification("⚠️ Empty pixel selection");
                return;
            }

            var targets = GetMagicWandTargetSprites(_pixelRectSprite);
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
                _pixelSelectionMasks.Clear();

            foreach (var sprite in targets)
            {
                PixelSelectionMask mask = newMask;
                if (sprite != _pixelRectSprite && sprite.Source is BitmapSource targetBs)
                {
                    mask = PixelSelectionMask.FromRectangle(left, top, width, height, targetBs.PixelWidth, targetBs.PixelHeight);
                }
                if (mask.Count == 0)
                    continue;
                ApplyPixelSelectionMaskForSprite(sprite, mask, Keyboard.Modifiers);
                EnsureSpriteActiveForPixelMask(sprite);
            }

            SyncSelectedPixelsFromPrimary();
            RefreshAllFreeFormOverlays();
            UpdateSelectionSizeDisplay();
            this.Focus();
            ShowNotification($"✅ Pixel rectangle: {GetTotalPixelMaskCount()} px");
        }

        /// <summary>
        /// Gets the name of a sprite for display purposes
        /// </summary>
        private string GetSpriteName(System.Windows.Controls.Image sprite)
        {
            // Try to find the sprite in the list to get its name
            foreach (SpriteItem item in SpriteListBox.Items)
            {
                if (item.Image == sprite)
                {
                    return item.Name;
                }
            }
            return "Unknown Sprite";
        }

        /// <summary>
        /// Handles mouse down in selection mode for Tibia sprite selection
        /// </summary>
        private bool HandleSelectionModeMouseDown(MouseButtonEventArgs e, System.Windows.Point mousePos)
        {
            if (!_isSelectionMode) return false;

            // Check if clicking on existing selection rectangle to drag it
            if (e.Source == _selectionRectangle && _selectionRectangle.Visibility == Visibility.Visible)
            {
                StartSelectionDragging(mousePos);
                return true;
            }
            
            StartNewSelection(mousePos);
            return true;
        }

        /// <summary>
        /// Starts dragging an existing selection rectangle
        /// </summary>
        private void StartSelectionDragging(System.Windows.Point mousePos)
        {
            _isDraggingSelection = true;
            _selectionDragOffset = new System.Windows.Point(
                mousePos.X - Canvas.GetLeft(_selectionRectangle),
                mousePos.Y - Canvas.GetTop(_selectionRectangle)
            );
            SpriteCanvas.CaptureMouse();
            this.Focus();
        }

        /// <summary>
        /// Starts a new selection rectangle for selecting Tibia sprites
        /// </summary>
        private void StartNewSelection(System.Windows.Point mousePos)
        {
            _isSelecting = true;
            
            // Snap start position to grid if enabled
            _selectionStart = _snapToGrid ? SnapToGrid(mousePos) : mousePos;
            
            // Hide previous selection and start new one
            _selectionRectangle.Visibility = Visibility.Collapsed;
            ClearSelectionHandles();
            Canvas.SetLeft(_selectionRectangle, _selectionStart.X);
            Canvas.SetTop(_selectionRectangle, _selectionStart.Y);
            _selectionRectangle.Width = 0;
            _selectionRectangle.Height = 0;
            _selectionRectangle.Visibility = Visibility.Visible;
            
            SpriteCanvas.CaptureMouse();
            this.Focus();
        }

        /// <summary>
        /// Handles element dragging or selection (sprites or grid guides)
        /// </summary>
        private void HandleElementDragOrSelect(MouseButtonEventArgs e, System.Windows.Point mousePos)
        {
            draggedElement = e.Source as UIElement;
            selectedElement = null;
            
            if (draggedElement != null && draggedElement != SpriteCanvas)
            {
                // In boundary mirror mode, prevent sprite dragging
                if (_isBoundaryMirrorMode && draggedElement is System.Windows.Controls.Image)
                {
                    SelectSpriteForBoundaryMirror(draggedElement as System.Windows.Controls.Image);
                    return;
                }
                HandleElementSelected(draggedElement, mousePos);
            }
            else
            {
                // Clicked on empty space, clear all selections
                if (_isBoundaryMirrorMode)
                {
                    // Keep overlays; only clear if explicitly exiting
                    return;
                }
                ClearAllSelections();
            }
        }

        /// <summary>
        /// Handles when an element (sprite or guide) is selected
        /// </summary>
        private void HandleElementSelected(UIElement element, System.Windows.Point mousePos)
        {
            if (_isBoundaryMirrorMode)
            {
                // In boundary mirror mode, clicking an image selects it for bounding overlays; block drag
                if (element is System.Windows.Controls.Image img)
                {
                    SelectSpriteForBoundaryMirror(img);
                    // do not capture mouse for dragging
                    return;
                }
            }
            // Check if this is a grid guide rectangle
            if (element is System.Windows.Shapes.Rectangle)
            {
                isVerticalGuide = (element == GridOffsetXGuide || element == GridTotalWidthGuide);
            }
            else
            {
                // Handle sprite selection (single or multi-select)
                if (Keyboard.Modifiers == ModifierKeys.Control)
                {
                    ToggleElementSelection(element);
                }
                else
                {
                    ClearAllSelections();
                    selectedElement = element;
                    AddToSelection(element);
                }
            }

            // Prepare for dragging
            element.CaptureMouse();
            Panel.SetZIndex(element, GetMaxZIndex() + 1);

            // Calculate mouse offset from element position
            var (x, y) = GetCanvasPosition(element);
            mouseOffset = new System.Windows.Point(mousePos.X - x, mousePos.Y - y);
            
            // Capture initial positions for undo/redo (only for sprites, not grid guides)
            if (!(element is System.Windows.Shapes.Rectangle))
            {
                _dragStartPositions.Clear();
                foreach (var selectedElement in _selectedElements)
                {
                    var pos = GetCanvasPosition(selectedElement);
                    _dragStartPositions[selectedElement] = new System.Windows.Point(pos.x, pos.y);
                }
            }
            
            this.Focus();
        }

        private void Canvas_MouseMove(object sender, MouseEventArgs e)
        {
            System.Windows.Point mousePos = e.GetPosition(SpriteCanvas);
            
            // Update coordinates display
            CoordinatesText.Text = $"X: {mousePos.X:F0}, Y: {mousePos.Y:F0}";
            UpdateLoupeView(mousePos);
            
            // Boundary mirror: handle vertex dragging
            if (_isBoundaryMirrorMode && _boundaryMirrorSelectedSprite != null && (_isDraggingBoundaryVertex1 || _isDraggingBoundaryVertex2))
            {
                HandleBoundaryMirrorVertexDragging(mousePos);
                e.Handled = true;
                return;
            }

            // Handle different mouse move scenarios (skip drag when boundary mirror active)
            if (HandleSpriteCanvasResizing(mousePos)) return;
            if (HandleSelectionResizing(mousePos)) return; // Handle selection resizing first
            if (HandleSelectionDrawing(mousePos)) return;
            if (HandlePixelRectDrawing(mousePos)) return;
            if (HandleSelectionDragging(mousePos)) return;
            if (HandleMagicWandSelectionDragging(mousePos)) return;

            if (_isMagicWandMode)
                UpdateMagicWandHoverPreview(mousePos);
            else
                ClearWandHoverPreview();
            
            if (!_isBoundaryMirrorMode)
            {
                HandleElementDragging(mousePos);
            }
        }

        /// <summary>
        /// Handles resizing the selection rectangle via handles
        /// </summary>
        private bool HandleSelectionResizing(System.Windows.Point mousePos)
        {
            if (!_isResizingSelection || _resizeHandleIndex < 0) return false;

            ResizeSelection(mousePos);
            return true;
        }

        /// <summary>
        /// Handles drawing the selection rectangle as user drags
        /// </summary>
        private bool HandleSelectionDrawing(System.Windows.Point mousePos)
        {
            if (!_isSelecting) return false;

            // Snap current mouse position to grid if enabled
            System.Windows.Point currentPos = _snapToGrid ? SnapToGrid(mousePos) : mousePos;
            
            double left = Math.Min(_selectionStart.X, currentPos.X);
            double top = Math.Min(_selectionStart.Y, currentPos.Y);
            double width = Math.Abs(currentPos.X - _selectionStart.X);
            double height = Math.Abs(currentPos.Y - _selectionStart.Y);
            
            Canvas.SetLeft(_selectionRectangle, left);
            Canvas.SetTop(_selectionRectangle, top);
            _selectionRectangle.Width = width;
            _selectionRectangle.Height = height;
            
            // Update handles if they exist
            if (_selectionHandles.Count > 0)
            {
                UpdateSelectionHandles();
            }
            
            // Update selection size display
            UpdateSelectionSizeDisplay();
            
            return true;
        }

        /// <summary>
        /// Handles dragging an existing selection rectangle
        /// </summary>
        private bool HandleSelectionDragging(System.Windows.Point mousePos)
        {
            if (!_isDraggingSelection) return false;

            // Don't snap to grid when dragging selection - follow mouse smoothly
            double newLeft = mousePos.X - _selectionDragOffset.X;
            double newTop = mousePos.Y - _selectionDragOffset.Y;
            
            // Keep selection within canvas bounds
            newLeft = Math.Max(0, Math.Min(newLeft, CANVAS_SIZE - _selectionRectangle.Width));
            newTop = Math.Max(0, Math.Min(newTop, CANVAS_SIZE - _selectionRectangle.Height));
            
            Canvas.SetLeft(_selectionRectangle, newLeft);
            Canvas.SetTop(_selectionRectangle, newTop);
            
            // Update handles to follow the selection rectangle
            UpdateSelectionHandles();
            
            // Update selection size display
            UpdateSelectionSizeDisplay();
            
            return true;
        }

        /// <summary>
        /// Handles dragging pixel selections with a shared delta across all selected sprites.
        /// </summary>
        private bool HandleMagicWandSelectionDragging(System.Windows.Point mousePos)
        {
            if (!_isDraggingMagicWandSelection ||
                _selectedSpriteForMagicWand == null ||
                !_pixelDragOriginalOverlayPositions.TryGetValue(_selectedSpriteForMagicWand, out var primaryOrigin))
                return false;

            // Desired delta from the primary overlay's original position
            double desiredLeft = mousePos.X - _magicWandDragOffset.X;
            double desiredTop = mousePos.Y - _magicWandDragOffset.Y;
            int requestedDx = (int)Math.Round(desiredLeft - primaryOrigin.X);
            int requestedDy = (int)Math.Round(desiredTop - primaryOrigin.Y);

            TryClampSharedPixelMoveDelta(requestedDx, requestedDy, out int dx, out int dy);

            foreach (var kv in _pixelDragOriginalOverlayPositions)
            {
                if (!_freeFormOverlaysBySprite.TryGetValue(kv.Key, out var overlay))
                    continue;
                Canvas.SetLeft(overlay, kv.Value.X + dx);
                Canvas.SetTop(overlay, kv.Value.Y + dy);
            }

            return true;
        }

        /// <summary>
        /// Clamps a requested pixel delta so every active mask selection stays inside its canvas.
        /// Uses the intersection of per-sprite allowed ranges so all sprites move together.
        /// </summary>
        private bool TryClampSharedPixelMoveDelta(int requestedDx, int requestedDy, out int deltaX, out int deltaY)
        {
            deltaX = 0;
            deltaY = 0;

            int minDx = int.MinValue;
            int maxDx = int.MaxValue;
            int minDy = int.MinValue;
            int maxDy = int.MaxValue;
            bool any = false;

            foreach (var kv in _pixelSelectionMasks)
            {
                if (kv.Value.Count == 0)
                    continue;
                if (kv.Key.Source is not BitmapSource bitmap)
                    continue;

                var bounds = kv.Value.GetBounds();
                if (bounds.IsEmpty)
                    continue;

                any = true;
                int width = bitmap.PixelWidth;
                int height = bitmap.PixelHeight;
                int minX = (int)bounds.X;
                int minY = (int)bounds.Y;
                int maxX = (int)(bounds.X + bounds.Width - 1);
                int maxY = (int)(bounds.Y + bounds.Height - 1);

                minDx = Math.Max(minDx, -minX);
                maxDx = Math.Min(maxDx, (width - 1) - maxX);
                minDy = Math.Max(minDy, -minY);
                maxDy = Math.Min(maxDy, (height - 1) - maxY);
            }

            if (!any || minDx > maxDx || minDy > maxDy)
                return false;

            deltaX = Math.Clamp(requestedDx, minDx, maxDx);
            deltaY = Math.Clamp(requestedDy, minDy, maxDy);
            return deltaX != 0 || deltaY != 0;
        }

        /// <summary>
        /// Nudges all active pixel mask selections by the given pixel delta (Ctrl+Arrow).
        /// </summary>
        private void NudgeSelectedPixels(int deltaX, int deltaY)
        {
            if ((deltaX == 0 && deltaY == 0) || !HasPixelMaskSelection())
                return;

            var targets = _pixelSelectionMasks
                .Where(kv => kv.Value.Count > 0)
                .Select(kv => (sprite: kv.Key, pixels: kv.Value.ToHashSet()))
                .ToList();

            foreach (var (sprite, pixels) in targets)
            {
                int dx = deltaX;
                int dy = deltaY;
                MoveSelectedPixelsInImage(sprite, pixels, ref dx, ref dy);
            }

            SyncSelectedPixelsFromPrimary();
            UpdateSelectionSizeDisplay();
            RefreshOnionSkin();
        }

        /// <summary>
        /// Clamps a pixel move so every selected pixel stays inside the image canvas.
        /// Returns false when the clamped delta is zero (nothing to move).
        /// </summary>
        private static bool TryClampPixelMoveDelta(
            HashSet<System.Windows.Point> selectedPixels,
            int width,
            int height,
            ref int deltaX,
            ref int deltaY)
        {
            if (selectedPixels == null || selectedPixels.Count == 0 || width <= 0 || height <= 0)
            {
                deltaX = 0;
                deltaY = 0;
                return false;
            }

            int minX = int.MaxValue, minY = int.MaxValue;
            int maxX = int.MinValue, maxY = int.MinValue;
            foreach (var pixel in selectedPixels)
            {
                int x = (int)pixel.X;
                int y = (int)pixel.Y;
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
            }

            // Keep the selection AABB fully inside [0, width) × [0, height)
            int minDeltaX = -minX;
            int maxDeltaX = (width - 1) - maxX;
            int minDeltaY = -minY;
            int maxDeltaY = (height - 1) - maxY;

            deltaX = Math.Clamp(deltaX, minDeltaX, maxDeltaX);
            deltaY = Math.Clamp(deltaY, minDeltaY, maxDeltaY);
            return deltaX != 0 || deltaY != 0;
        }

        /// <summary>
        /// Moves selected pixels within the image by the specified offset.
        /// Delta is clamped so content never leaves the image canvas.
        /// </summary>
        private bool MoveSelectedPixelsInImage(
            System.Windows.Controls.Image sprite,
            HashSet<System.Windows.Point> selectedPixels,
            ref int deltaX,
            ref int deltaY)
        {
            if (selectedPixels.Count == 0) return false;
            
            // Get the original bitmap
            var originalBitmap = sprite.Source as BitmapSource;
            if (originalBitmap == null) return false;
            
            // Convert to writable bitmap
            var writableBitmap = new WriteableBitmap(originalBitmap);
            var width = writableBitmap.PixelWidth;
            var height = writableBitmap.PixelHeight;

            if (!TryClampPixelMoveDelta(selectedPixels, width, height, ref deltaX, ref deltaY))
                return false;
            
            // Create a copy of the original for undo
            var originalBitmapCopy = new WriteableBitmap(originalBitmap);
            
            // Extract pixel data
            var pixelData = new byte[width * height * 4]; // 4 bytes per pixel (BGRA)
            writableBitmap.CopyPixels(pixelData, width * 4, 0);
            
            // Create a temporary array to store the moved pixels
            var tempPixelData = new byte[width * height * 4];
            Array.Copy(pixelData, tempPixelData, pixelData.Length);
            
            // First, clear the original positions
            foreach (var pixel in selectedPixels)
            {
                int x = (int)pixel.X;
                int y = (int)pixel.Y;
                
                if (x >= 0 && x < width && y >= 0 && y < height)
                {
                    int index = (y * width + x) * 4;
                    tempPixelData[index] = 0;     // B
                    tempPixelData[index + 1] = 0; // G
                    tempPixelData[index + 2] = 0; // R
                    tempPixelData[index + 3] = 0; // A (transparent)
                }
            }
            
            // Then, place pixels at new positions (guaranteed in-bounds after clamp)
            foreach (var pixel in selectedPixels)
            {
                int originalX = (int)pixel.X;
                int originalY = (int)pixel.Y;
                int newX = originalX + deltaX;
                int newY = originalY + deltaY;
                
                if (originalX >= 0 && originalX < width && originalY >= 0 && originalY < height &&
                    newX >= 0 && newX < width && newY >= 0 && newY < height)
                {
                    int originalIndex = (originalY * width + originalX) * 4;
                    int newIndex = (newY * width + newX) * 4;
                        
                    tempPixelData[newIndex] = pixelData[originalIndex];         // B
                    tempPixelData[newIndex + 1] = pixelData[originalIndex + 1]; // G
                    tempPixelData[newIndex + 2] = pixelData[originalIndex + 2]; // R
                    tempPixelData[newIndex + 3] = pixelData[originalIndex + 3]; // A
                }
            }
            
            // Update the bitmap
            writableBitmap.WritePixels(new Int32Rect(0, 0, width, height), tempPixelData, width * 4, 0);
            
            // Update the sprite source
            sprite.Source = writableBitmap;
            
            // Create undo command
            var command = new MagicWandPixelMoveCommand(sprite, originalBitmapCopy, writableBitmap, selectedPixels, deltaX, deltaY);
            _undoRedoManager.AddCommand(command);
            
            // Update the selected pixels positions for the overlay
            var newSelectedPixels = new HashSet<System.Windows.Point>();
            foreach (var pixel in selectedPixels)
            {
                int newX = (int)pixel.X + deltaX;
                int newY = (int)pixel.Y + deltaY;
                newSelectedPixels.Add(new System.Windows.Point(newX, newY));
            }
            
            _selectedPixels = newSelectedPixels;

            if (_pixelSelectionMasks.TryGetValue(sprite, out var movedMask) &&
                movedMask.Width == width && movedMask.Height == height)
            {
                movedMask.Clear();
                foreach (var p in newSelectedPixels)
                    movedMask[(int)p.X, (int)p.Y] = true;
                RefreshFreeFormOverlayForSprite(sprite, movedMask);
            }

            return true;
        }

        /// <summary>
        /// Handles dragging elements (Tibia sprites or grid guides)
        /// </summary>
        private void HandleElementDragging(System.Windows.Point mousePos)
        {
            if (draggedElement == null || !draggedElement.IsMouseCaptured) return;
            if (_isBoundaryMirrorMode && draggedElement is System.Windows.Controls.Image)
            {
                // Block sprite dragging during boundary mirror mode
                return;
            }
            double newX = mousePos.X - mouseOffset.X;
            double newY = mousePos.Y - mouseOffset.Y;

            // Clamp to canvas bounds
            FrameworkElement element = draggedElement as FrameworkElement;
            var (elementWidth, elementHeight) = element != null ? GetElementSize(element) : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);

            newX = Math.Max(0, Math.Min(CANVAS_SIZE - elementWidth - _gridWidth, newX));
            newY = Math.Max(0, Math.Min(CANVAS_SIZE - elementHeight - _gridHeight, newY));

            // Handle grid guides vs sprites differently
            if (draggedElement is System.Windows.Shapes.Rectangle)
            {
                DragGridGuide(newX, newY);
            }
            else
            {
                DragSprite(newX, newY);
            }
        }

        /// <summary>
        /// Handles dragging a grid guide and updating grid parameters
        /// </summary>
        private void DragGridGuide(double newX, double newY)
        {
            // Enforce minimum gap between offset and total guides
            if (draggedElement == GridOffsetXGuide && Canvas.GetLeft(GridTotalWidthGuide) < newX + MIN_GUIDE_GAP)
            {
                newX = Canvas.GetLeft(GridTotalWidthGuide) - MIN_GUIDE_GAP;
            }
            else if (draggedElement == GridTotalWidthGuide && Canvas.GetLeft(GridOffsetXGuide) > newX - MIN_GUIDE_GAP)
            {
                newX = Canvas.GetLeft(GridOffsetXGuide) + MIN_GUIDE_GAP;
            }
            else if (draggedElement == GridOffsetYGuide && Canvas.GetTop(GridTotalHeightGuide) < newY + MIN_GUIDE_GAP)
            {
                newY = Canvas.GetTop(GridTotalHeightGuide) - MIN_GUIDE_GAP;
            }
            else if (draggedElement == GridTotalHeightGuide && Canvas.GetTop(GridOffsetYGuide) > newY - MIN_GUIDE_GAP)
            {
                newY = Canvas.GetTop(GridOffsetYGuide) + MIN_GUIDE_GAP;
            }
            
            Canvas.SetLeft(draggedElement, newX);
            Canvas.SetTop(draggedElement, newY);
            
            // Update grid parameters from current guide positions
            _gridOffsetX = Canvas.GetLeft(GridOffsetXGuide);
            _gridOffsetY = Canvas.GetTop(GridOffsetYGuide);
            double totalWidthPos = Canvas.GetLeft(GridTotalWidthGuide);
            double totalHeightPos = Canvas.GetTop(GridTotalHeightGuide);
            _gridTotalWidth = totalWidthPos - _gridOffsetX;
            _gridTotalHeight = totalHeightPos - _gridOffsetY;
            
            // Redraw grid with new offset
            DrawGrid();
            
            // Update UI elements
            UpdateTextBoxes();
            UpdateStatusBar();
        }

        /// <summary>
        /// Handles dragging a Tibia sprite and updating UI
        /// </summary>
        private void DragSprite(double newX, double newY)
        {
            Canvas.SetLeft(draggedElement, newX);
            Canvas.SetTop(draggedElement, newY);
            
            // Update selection border position if this is a selected element
            if (_selectedElements.Contains(draggedElement))
            {
                UpdateSelectionBorder(draggedElement);
            }
            
            // Update sprite list positions if this is an image
            if (draggedElement is System.Windows.Controls.Image draggedImage)
            {
                UpdateSpriteListPositions();
                if (_pixelSelectionMasks.TryGetValue(draggedImage, out var mask))
                    RefreshFreeFormOverlayForSprite(draggedImage, mask);
            }
        }

        private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_isBoundaryMirrorMode)
            {
                _isDraggingBoundaryVertex1 = false;
                _isDraggingBoundaryVertex2 = false;
                SpriteCanvas.ReleaseMouseCapture();
                e.Handled = true;
                // Do not proceed to default drag-end logic if we were dragging vertices
                if (draggedElement == null)
                {
                    return;
                }
            }
            // Handle handle resizing completion first
            if (_isResizingSpriteCanvas)
            {
                CommitSpriteCanvasResize();
                SpriteCanvas.ReleaseMouseCapture();
                e.Handled = true;
                return;
            }

            if (_isResizingSelection)
            {
                _isResizingSelection = false;
                _resizeHandleIndex = -1;
                SpriteCanvas.ReleaseMouseCapture();
                return;
            }
            
            // Handle selection completion
            if (_isSelecting)
            {
                _isSelecting = false;
                SpriteCanvas.ReleaseMouseCapture();
                
                // If selection is too small, hide it
                if (_selectionRectangle.Width < MIN_SELECTION_SIZE && _selectionRectangle.Height < MIN_SELECTION_SIZE)
                {
                    _selectionRectangle.Visibility = Visibility.Collapsed;
                    ClearSelectionHandles();
                    UpdateSelectionSizeDisplay();
                }
                else
                {
                    // Create handles for completed selection
                    CreateSelectionHandles();
                }
                return;
            }
            
            // Handle selection rectangle drag completion
            if (_isDraggingSelection)
            {
                _isDraggingSelection = false;
                SpriteCanvas.ReleaseMouseCapture();
                
                // Apply snap-to-grid when drag ends (if enabled)
                if (_snapToGrid)
                {
                    double currentLeft = Canvas.GetLeft(_selectionRectangle);
                    double currentTop = Canvas.GetTop(_selectionRectangle);
                    
                    System.Windows.Point currentPosition = new System.Windows.Point(currentLeft, currentTop);
                    System.Windows.Point snappedPosition = SnapToGrid(currentPosition);
                    
                    Canvas.SetLeft(_selectionRectangle, snappedPosition.X);
                    Canvas.SetTop(_selectionRectangle, snappedPosition.Y);
                    
                    // Update handles after snap-to-grid
                    UpdateSelectionHandles();
                }
                return;
            }
            
            if (_isDrawingPixelRect)
            {
                var endPos = e.GetPosition(SpriteCanvas);
                CompletePixelRectSelection(endPos);
                return;
            }

            // Handle magic wand selection drag completion
            if (_isDraggingMagicWandSelection)
            {
                _isDraggingMagicWandSelection = false;
                SpriteCanvas.ReleaseMouseCapture();

                int pixelDeltaX = 0;
                int pixelDeltaY = 0;
                if (_selectedSpriteForMagicWand != null &&
                    _pixelDragOriginalOverlayPositions.TryGetValue(_selectedSpriteForMagicWand, out var origin) &&
                    _freeFormOverlaysBySprite.TryGetValue(_selectedSpriteForMagicWand, out var completedOverlay))
                {
                    pixelDeltaX = (int)Math.Round(Canvas.GetLeft(completedOverlay) - origin.X);
                    pixelDeltaY = (int)Math.Round(Canvas.GetTop(completedOverlay) - origin.Y);
                }

                _pixelDragOriginalOverlayPositions.Clear();

                if (pixelDeltaX != 0 || pixelDeltaY != 0)
                {
                    // Shared clamp, then move every sprite with a pixel selection (same as Ctrl+Arrow)
                    TryClampSharedPixelMoveDelta(pixelDeltaX, pixelDeltaY, out pixelDeltaX, out pixelDeltaY);
                    if (pixelDeltaX != 0 || pixelDeltaY != 0)
                    {
                        int spriteCount = _pixelSelectionMasks.Count(kv => kv.Value.Count > 0);
                        NudgeSelectedPixels(pixelDeltaX, pixelDeltaY);
                        ShowNotification(spriteCount > 1
                            ? $"🪄 Moved pixel selection on {spriteCount} sprites by {pixelDeltaX}, {pixelDeltaY} px"
                            : $"🪄 Moved magic wand selection by {pixelDeltaX}, {pixelDeltaY} pixels");
                    }
                }
                return;
            }
            
            if (draggedElement != null)
            {
                // Apply snap-to-grid when drag ends (if enabled)
                if (_snapToGrid)
                {
                    double currentLeft = double.IsNaN(Canvas.GetLeft(draggedElement)) ? 0 : Canvas.GetLeft(draggedElement);
                    double currentTop = double.IsNaN(Canvas.GetTop(draggedElement)) ? 0 : Canvas.GetTop(draggedElement);

                    System.Windows.Point currentPosition = new System.Windows.Point(currentLeft, currentTop);
                    System.Windows.Point snappedPosition = SnapToGrid(currentPosition);

                    Canvas.SetLeft(draggedElement, snappedPosition.X);
                    Canvas.SetTop(draggedElement, snappedPosition.Y);
                    
                    // Update grid parameters after snapping if this is a grid guideline
                    if (draggedElement is System.Windows.Shapes.Rectangle)
                    {
                        _gridOffsetX = Canvas.GetLeft(GridOffsetXGuide);
                        _gridOffsetY = Canvas.GetTop(GridOffsetYGuide);
                        double totalWidthPos = Canvas.GetLeft(GridTotalWidthGuide);
                        double totalHeightPos = Canvas.GetTop(GridTotalHeightGuide);
                        _gridTotalWidth = totalWidthPos - _gridOffsetX;
                        _gridTotalHeight = totalHeightPos - _gridOffsetY;
                        
                        // Redraw grid with new offset after snapping
                        DrawGrid();
                        
                        // Update UI elements
                        UpdateTextBoxes();
                        UpdateStatusBar();
                    }
                    
                     // Update selection border position after snapping
                     if (_selectedElements.Contains(draggedElement))
                     {
                         UpdateSelectionBorder(draggedElement);
                     }
                     
                     // Update sprite list positions if this is an image
                     if (draggedElement is System.Windows.Controls.Image)
                     {
                         UpdateSpriteListPositions();
                     }
                }
                
                // Create undo command for moved sprites (not grid guides)
                if (!(draggedElement is System.Windows.Shapes.Rectangle) && _dragStartPositions.Count > 0)
                {
                    var movedSprites = new List<UIElement>();
                    var oldPositions = new List<System.Windows.Point>();
                    var newPositions = new List<System.Windows.Point>();

                    foreach (var kvp in _dragStartPositions)
                    {
                        var sprite = kvp.Key;
                        var oldPos = kvp.Value;
                        var newPos = GetCanvasPosition(sprite);
                        
                        // Only create command if sprite actually moved
                        if (Math.Abs(oldPos.X - newPos.x) > 0.1 || Math.Abs(oldPos.Y - newPos.y) > 0.1)
                        {
                            movedSprites.Add(sprite);
                            oldPositions.Add(oldPos);
                            newPositions.Add(new System.Windows.Point(newPos.x, newPos.y));
                        }
                    }

                    if (movedSprites.Count > 0)
                    {
                        var command = new MoveSpriteCommand(movedSprites, oldPositions, newPositions, this);
                        _undoRedoManager.AddCommand(command); // Already executed, just track
                    }

                    _dragStartPositions.Clear();
                }
                
                // Reset Z-index and release capture
                Panel.SetZIndex(draggedElement, 0);
                draggedElement.ReleaseMouseCapture();
                draggedElement = null;
            }
            
            // Update sprite info box after any mouse up event
            UpdateSpriteInfoBoxFromCanvas();
        }

        private void SpriteCanvasEditor_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
            {
                ShowInfoDialog();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (HasPixelMaskSelection())
                {
                    ClearPixelMaskSelectionOnly();
                    ShowNotification("Selection cleared");
                    e.Handled = true;
                    return;
                }
            }

            // Handle Delete key to delete selected objects or clear masked pixels
            if (e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
            {
                DeleteTool_Click(sender, null);
                e.Handled = true;
                return;
            }
            
            // Handle Ctrl + A to select all sprites
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.A)
            {
                SelectAllSprites();
                e.Handled = true;
                return;
            }
            
            // Handle Ctrl + Z to undo
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z)
            {
                PerformUndo();
                e.Handled = true;
                return;
            }
            
            // Handle Ctrl + Y or Ctrl + Shift + Z to redo
            if ((Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y) ||
                (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z))
            {
                PerformRedo();
                e.Handled = true;
                return;
            }
            
            // Handle Ctrl + C to copy (selection layer content if active, else whole sprites)
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C)
            {
                if (HasSelection() && CopyOrCutSelectionToClipboard(cut: false))
                {
                    e.Handled = true;
                    return;
                }
                CopySelectedSprites();
                e.Handled = true;
                return;
            }
            
            // Handle Ctrl + X to cut
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.X)
            {
                if (HasSelection() && CopyOrCutSelectionToClipboard(cut: true))
                {
                    e.Handled = true;
                    return;
                }
                CutSelectedSprites();
                e.Handled = true;
                return;
            }
            
            // Handle Ctrl + V to paste
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V)
            {
                PasteSprites();
                e.Handled = true;
                return;
            }
            
            // Handle Ctrl + G to reset grid guides
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.G)
            {
                ResetGridGuides();
                e.Handled = true;
                return;
            }
            
            // Handle Ctrl + Arrow keys for 1-pixel movement
            if (Keyboard.Modifiers == ModifierKeys.Control &&
                (e.Key == Key.Left || e.Key == Key.Right || e.Key == Key.Up || e.Key == Key.Down))
            {
                int deltaX = 0, deltaY = 0;
                switch (e.Key)
                {
                    case Key.Left:
                        deltaX = -KEYBOARD_MOVE_DELTA;
                        break;
                    case Key.Right:
                        deltaX = KEYBOARD_MOVE_DELTA;
                        break;
                    case Key.Up:
                        deltaY = -KEYBOARD_MOVE_DELTA;
                        break;
                    case Key.Down:
                        deltaY = KEYBOARD_MOVE_DELTA;
                        break;
                }

                // Prefer nudging selected pixels (Magic Wand / Pixel Rect) over moving whole sprites
                if (HasPixelMaskSelection())
                {
                    NudgeSelectedPixels(deltaX, deltaY);
                    e.Handled = true;
                    return;
                }

                if (_selectedElements.Count == 0)
                    return;

                // Capture positions before movement for undo
                var movedSprites = new List<UIElement>();
                var oldPositions = new List<System.Windows.Point>();
                var newPositions = new List<System.Windows.Point>();

                foreach (var element in _selectedElements.ToList()) // ToList to avoid modification during iteration
                {
                    var (currentLeft, currentTop) = GetCanvasPosition(element);

                    double newLeft = currentLeft + deltaX;
                    double newTop = currentTop + deltaY;

                    // Only track sprites (Images), not grid guides
                    if (element is System.Windows.Controls.Image)
                    {
                        oldPositions.Add(new System.Windows.Point(currentLeft, currentTop));
                        movedSprites.Add(element);
                    }

                    // Bounds checking using helper method
                    SetCanvasPosition(element, newLeft, newTop, clampToBounds: true);

                    if (element is System.Windows.Controls.Image)
                    {
                        var finalPos = GetCanvasPosition(element);
                        newPositions.Add(new System.Windows.Point(finalPos.x, finalPos.y));
                    }

                    // Update selection border
                    UpdateSelectionBorder(element);
                }

                // Create undo command for keyboard movement
                if (movedSprites.Count > 0)
                {
                    var command = new MoveSpriteCommand(movedSprites, oldPositions, newPositions, this);
                    _undoRedoManager.AddCommand(command);
                }

                // Prevent the event from bubbling to ScrollViewer
                e.Handled = true;
            }
        }

        #endregion

        #region Grid Control Guides



        private void UpdateTextBoxes()
        {
            _updatingFromGuides = true; // Prevent text box change events from triggering updates
            
            if (GridWidthTextBox != null) GridWidthTextBox.Text = ((int)_gridWidth).ToString();
            if (GridHeightTextBox != null) GridHeightTextBox.Text = ((int)_gridHeight).ToString();
            if (GridOffsetXTextBox != null) GridOffsetXTextBox.Text = ((int)_gridOffsetX).ToString();
            if (GridOffsetYTextBox != null) GridOffsetYTextBox.Text = ((int)_gridOffsetY).ToString();
            
            _updatingFromGuides = false; // Re-enable text box change events
            
            // Note: We don't update total size text boxes here as they're not part of the current UI
            // Total size is controlled only by dragging the guides
        }

        public void ResetGridGuides()
        {
            _gridOffsetX = DEFAULT_GRID_OFFSET;
            _gridOffsetY = DEFAULT_GRID_OFFSET;
            _gridWidth = DEFAULT_GRID_SIZE;
            _gridHeight = DEFAULT_GRID_SIZE;
            _gridTotalWidth = DEFAULT_GRID_TOTAL_SIZE;
            _gridTotalHeight = DEFAULT_GRID_TOTAL_SIZE;
            
            UpdateGridGuidePositions();
            DrawGrid();
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Adds a Tibia sprite image from a file path to the canvas at the specified position.
        /// The sprite will be snapped to the grid if snap-to-grid is enabled.
        /// </summary>
        /// <param name="imagePath">Full path to the sprite image file (PNG/BMP)</param>
        /// <param name="position">Position on canvas where sprite will be placed</param>
        public void AddSpriteToCanvas(string imagePath, System.Windows.Point position)
        {
            try
            {
                using var image = ImageSharpConverter.LoadImage(imagePath);
                AddSpriteToCanvas(image, position, imagePath);
            }
            catch (Exception ex)
            {
                ShowNotification($"Failed to load Tibia sprite: {ex.Message}");
            }
        }

        /// <summary>
        /// Adds a Tibia sprite image to the canvas at the specified position.
        /// The sprite will be rendered with pixel-perfect settings (no stretching, nearest neighbor).
        /// </summary>
        /// <param name="image">ImageSharp Rgba32 image containing the sprite</param>
        /// <param name="position">Position on canvas where sprite will be placed</param>
        /// <param name="imagePath">Optional image path for naming the sprite</param>
        public System.Windows.Controls.Image AddSpriteToCanvas(SixLabors.ImageSharp.Image<Rgba32> image, System.Windows.Point position, string imagePath = null)
        {
            try
            {
                // Create pixel-perfect sprite image using helper method
                var sprite = CreatePixelArtImage(
                    ImageSharpConverter.ToBitmapSource(image),
                    image.Width,
                    image.Height
                );
                
                // Ensure proper transparency handling
                sprite.OpacityMask = null;
                
                position = SnapToGrid(position);
                SetCanvasPosition(sprite, position.X, position.Y, clampToBounds: false);
                
                SpriteCanvas.Children.Add(sprite);
                AddSpriteToList(sprite, imagePath);
                return sprite;
            }
            catch (Exception ex)
            {
                ShowNotification($"Failed to add Tibia sprite to canvas: {ex.Message}");
                return null;
            }
        }

        public System.Windows.Controls.Image AddSpriteToCanvas(BitmapSource source, System.Windows.Point position, string name = null)
        {
            try
            {
                if (source == null)
                    return null;

                var sprite = CreatePixelArtImage(source, source.PixelWidth, source.PixelHeight);
                sprite.OpacityMask = null;

                position = SnapToGrid(position);
                SetCanvasPosition(sprite, position.X, position.Y, clampToBounds: false);

                SpriteCanvas.Children.Add(sprite);
                AddSpriteToList(sprite, name);
                return sprite;
            }
            catch (Exception ex)
            {
                ShowNotification($"Failed to add sprite to canvas: {ex.Message}");
                return null;
            }
        }

        public IReadOnlyList<BitmapSource> GetSelectedSpriteImages()
        {
            return _selectedElements
                .OfType<System.Windows.Controls.Image>()
                .Select(image => image.Source as BitmapSource)
                .Where(source => source != null)
                .ToList();
        }

        public bool HasCanvasContent => _spriteItems != null && _spriteItems.Count > 0;

        public bool HasUnsavedCanvas =>
            _spriteItems != null && _spriteItems.Any(item => item?.Source != null && !item.Imported);

        public IReadOnlyList<BitmapSource> GetUnsavedSpriteImages()
        {
            return _spriteItems
                .Where(item => item?.Source != null && !item.Imported)
                .Select(item => item.Source)
                .ToList();
        }

        public void MarkSpritesImported(IEnumerable<BitmapSource> images)
        {
            if (images == null)
                return;

            var imported = new HashSet<BitmapSource>(images);
            foreach (var item in _spriteItems)
            {
                if (item?.Source != null && imported.Contains(item.Source))
                    item.Imported = true;
            }
        }

        /// <summary>
        /// Toggles the grid visibility on/off.
        /// The grid helps align Tibia sprites to standard 32x32 boundaries.
        /// </summary>
        public void ToggleGrid()
        {
            _showGrid = !_showGrid;
            DrawGrid();
            UpdateStatusBar();
        }

        /// <summary>
        /// Toggles snap-to-grid functionality on/off.
        /// When enabled, sprites snap to grid intersections for precise Tibia sprite alignment.
        /// </summary>
        public void ToggleSnapToGrid()
        {
            _snapToGrid = !_snapToGrid;
        }

        /// <summary>
        /// Sets the grid cell size. Standard Tibia sprites use 32x32.
        /// </summary>
        /// <param name="width">Grid cell width in pixels</param>
        /// <param name="height">Grid cell height in pixels</param>
        public void SetGridSize(double width, double height)
        {
            _gridWidth = width;
            _gridHeight = height;
            UpdateGridGuidePositions();
            DrawGrid();
        }

        /// <summary>
        /// Sets the grid offset position. Useful for aligning to sprite sheets.
        /// </summary>
        /// <param name="offsetX">X offset in pixels</param>
        /// <param name="offsetY">Y offset in pixels</param>
        public void SetGridOffset(double offsetX, double offsetY)
        {
            _gridOffsetX = offsetX;
            _gridOffsetY = offsetY;
            UpdateGridGuidePositions();
            DrawGrid();
        }

        #endregion

        #region Grid Controls Event Handlers

        private void GridSizeTextBox_TextChanged(object sender, RoutedEventArgs e)
        {
            if (_updatingFromGuides || GridWidthTextBox == null || GridHeightTextBox == null)
                return;
                
            if (double.TryParse(GridWidthTextBox.Text, out double width) && width > 0 &&
                double.TryParse(GridHeightTextBox.Text, out double height) && height > 0)
            {
                _gridWidth = width;
                _gridHeight = height;
                UpdateGridGuidePositions();
                DrawGrid();
            }
        }

        private void GridOffsetTextBox_TextChanged(object sender, RoutedEventArgs e)
        {
            if (_updatingFromGuides || GridOffsetXTextBox == null || GridOffsetYTextBox == null)
                return;
                
            if (double.TryParse(GridOffsetXTextBox.Text, out double offsetX) &&
                double.TryParse(GridOffsetYTextBox.Text, out double offsetY))
            {
                _gridOffsetX = offsetX;
                _gridOffsetY = offsetY;
                UpdateGridGuidePositions();
                DrawGrid();
            }
        }

        private void ShowGridCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (ShowGridCheckBox == null)
                return;
                
            _showGrid = ShowGridCheckBox.IsChecked ?? false;
            DrawGrid();
            DrawPixelGrid();
        }

        private void SnapToGridCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (SnapToGridCheckBox == null)
                return;
                
            _snapToGrid = SnapToGridCheckBox.IsChecked ?? false;
        }

        private void BackgroundComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (BackgroundComboBox == null || SpriteCanvas == null)
                return;

            var selectedItem = (ComboBoxItem)BackgroundComboBox.SelectedItem;
            if (selectedItem == null)
                return;

            string selection = selectedItem.Content.ToString();

            switch (selection)
            {
                case "Checkerboard":
                    var checkerboardBrush = (DrawingBrush)this.Resources["CheckerboardBrush"];
                    SpriteCanvas.Background = checkerboardBrush;
                    break;

                case "Solid Dark":
                    SpriteCanvas.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(45, 45, 45));
                    break;

                case "Solid Light":
                    SpriteCanvas.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(240, 240, 240));
                    break;

                case "Grid Only":
                    SpriteCanvas.Background = Brushes.White;
                    break;

                case "Transparent":
                    SpriteCanvas.Background = Brushes.Transparent;
                    break;
            }

            ShowNotification($"🎨 Background changed to: {selection}");
        }

        #endregion

        #region Selection Methods

        public void ClearSelection()
        {
            if (_selectionRectangle != null)
            {
                _selectionRectangle.Visibility = Visibility.Collapsed;
                StopMarchingAntsAnimation();
            }
            ClearSelectionHandles();
            _isSelecting = false;
            _isDraggingSelection = false;
            _isResizingSelection = false;
            
            // Update selection size display
            UpdateSelectionSizeDisplay();
            
            // Clear magic wand mode
            if (_isMagicWandMode)
            {
                ExitMagicWandMode();
            }
            
            // Clear free-form selection
            ClearFreeFormSelection();
            _pixelSelectionMasks.Clear();
            
            // Clear all object selections
            ClearAllSelections();
        }

        public bool HasSelection()
        {
            return (_selectionRectangle != null && _selectionRectangle.Visibility == Visibility.Visible) ||
                   HasPixelMaskSelection();
        }

        public Rect GetSelectionBounds()
        {
            if (!HasSelection())
                return Rect.Empty;
            
            if (HasPixelMaskSelection())
                return GetPixelMaskSelectionBounds();
            
            // Fall back to rectangle selection
            if (_selectionRectangle != null)
            {
                return new Rect(
                    Canvas.GetLeft(_selectionRectangle),
                    Canvas.GetTop(_selectionRectangle),
                    _selectionRectangle.Width,
                    _selectionRectangle.Height);
            }
                
            return Rect.Empty;
        }


        private void AddToSelection(UIElement element)
        {
            if (element == null || _selectedElements.Contains(element)) return;

            // Don't select grid guides or selection rectangles
            if (element is System.Windows.Shapes.Rectangle || element == _selectionRectangle) return;

            _selectedElements.Add(element);
            
            // Create selection border for this element (stroke scaled for current zoom)
            System.Windows.Shapes.Rectangle border = new System.Windows.Shapes.Rectangle
            {
                Stroke = Brushes.Orange,
                StrokeThickness = CanvasStrokeForScreenPixels(1.0),
                Fill = Brushes.Transparent,
                StrokeDashArray = CanvasDashForScreenPixels(2.5, 2.0),
                IsHitTestVisible = false
            };

            // Position and size the border using helper methods
            var (left, top) = GetCanvasPosition(element);
            var (width, height) = element is FrameworkElement fe ? GetElementSize(fe) : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);

            Canvas.SetLeft(border, left - SELECTION_BORDER_PADDING);
            Canvas.SetTop(border, top - SELECTION_BORDER_PADDING);
            border.Width = width + SELECTION_BORDER_EXTRA_SIZE;
            border.Height = height + SELECTION_BORDER_EXTRA_SIZE;

            SpriteCanvas.Children.Add(border);
            Panel.SetZIndex(border, SELECTION_BORDER_ZINDEX);
            _selectionBorders.Add(border);
            
            // Update sprite list selection
            UpdateSpriteListSelection();
            UpdateSpriteInfoBoxFromCanvas();
            HandleSelectionChangedForColorAdjust();
            RefreshSpriteCanvasHandles();
            RefreshOnionSkin();
        }

        private void RemoveFromSelection(UIElement element)
        {
            if (element == null || !_selectedElements.Contains(element)) return;

            int index = _selectedElements.IndexOf(element);
            _selectedElements.Remove(element);

            // Remove corresponding border
            if (index >= 0 && index < _selectionBorders.Count)
            {
                SpriteCanvas.Children.Remove(_selectionBorders[index]);
                _selectionBorders.RemoveAt(index);
            }
            
            // Update sprite list selection
            UpdateSpriteListSelection();
            HandleSelectionChangedForColorAdjust();
            RefreshSpriteCanvasHandles();
            RefreshOnionSkin();
        }

        private void ToggleElementSelection(UIElement element)
        {
            if (_selectedElements.Contains(element))
            {
                RemoveFromSelection(element);
            }
            else
            {
                AddToSelection(element);
            }
        }

        private void ClearAllSelections()
        {
            ClearPixelMaskSelectionOnly();

            // Remove all selection borders
            foreach (var border in _selectionBorders)
            {
                SpriteCanvas.Children.Remove(border);
            }
            _selectionBorders.Clear();
            _selectedElements.Clear();
            selectedElement = null;
            
            // Update sprite list selection
            UpdateSpriteListSelection();
            UpdateSpriteInfoBoxFromCanvas();
            HandleSelectionChangedForColorAdjust();
            RefreshSpriteCanvasHandles();
            RefreshOnionSkin();
        }

        /// <summary>
        /// Selects all sprites on the canvas (Ctrl+A)
        /// </summary>
        private void SelectAllSprites()
        {
            ClearAllSelections();
            
            // First, collect all sprite elements to avoid modifying collection during enumeration
            var spriteElements = new List<UIElement>();
            foreach (UIElement child in SpriteCanvas.Children)
            {
                // Select only image elements (sprites), not grid guides or selection rectangles
                if (child is System.Windows.Controls.Image image && 
                    child != _selectionRectangle)
                {
                    spriteElements.Add(child);
                }
            }
            
            // Now add all collected sprites to selection
            foreach (var sprite in spriteElements)
            {
                AddToSelection(sprite);
            }
            
            if (spriteElements.Count > 0)
            {
                ShowNotification($"✅ Selected all {spriteElements.Count} Tibia sprite(s)");
            }
            else
            {
                ShowNotification("ℹ️ No sprites on canvas to select");
            }
        }

        private void UpdateSelectionBorder(UIElement element)
        {
            int index = _selectedElements.IndexOf(element);
            if (index >= 0 && index < _selectionBorders.Count)
            {
                var border = _selectionBorders[index];
                
                // Get element bounds using helper methods
                var (left, top) = GetCanvasPosition(element);
                var (width, height) = element is FrameworkElement fe ? GetElementSize(fe) : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);

                // Update border position and size
                Canvas.SetLeft(border, left - SELECTION_BORDER_PADDING);
                Canvas.SetTop(border, top - SELECTION_BORDER_PADDING);
                border.Width = width + SELECTION_BORDER_EXTRA_SIZE;
                border.Height = height + SELECTION_BORDER_EXTRA_SIZE;
            }

            if (!_isResizingSpriteCanvas)
                UpdateSpriteCanvasHandles();

            RepositionOnionSkinOverlays();
        }

        #endregion

        #region Helper Methods - Bounds & Element Operations

        /// <summary>
        /// Gets the size of a FrameworkElement, defaulting to Tibia standard sprite size if not set
        /// </summary>
        private (double width, double height) GetElementSize(FrameworkElement element)
        {
            if (element == null) return (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);
            
            double width = element.ActualWidth > 0 ? element.ActualWidth : DEFAULT_ELEMENT_SIZE;
            double height = element.ActualHeight > 0 ? element.ActualHeight : DEFAULT_ELEMENT_SIZE;
            
            return (width, height);
        }

        /// <summary>
        /// Gets the position of an element on the canvas, handling NaN values
        /// </summary>
        private (double x, double y) GetCanvasPosition(UIElement element)
        {
            if (element == null) return (0, 0);
            
            double x = Canvas.GetLeft(element).NaNToZero();
            double y = Canvas.GetTop(element).NaNToZero();
            
            return (x, y);
        }

        /// <summary>
        /// Sets the position of an element on the canvas with bounds checking
        /// </summary>
        private void SetCanvasPosition(UIElement element, double x, double y, bool clampToBounds = true)
        {
            if (element == null) return;

            if (clampToBounds && element is FrameworkElement fe)
            {
                var (width, height) = GetElementSize(fe);
                x = Math.Max(0, Math.Min(CANVAS_SIZE - width, x));
                y = Math.Max(0, Math.Min(CANVAS_SIZE - height, y));
            }

            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
        }

        /// <summary>
        /// Gets the bounds rectangle of an element on the canvas
        /// </summary>
        private Rect GetElementBounds(UIElement element)
        {
            if (element == null) return Rect.Empty;
            
            var (x, y) = GetCanvasPosition(element);
            var (width, height) = element is FrameworkElement fe 
                ? GetElementSize(fe) 
                : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);
            
            return new Rect(x, y, width, height);
        }

        /// <summary>
        /// Creates a properly configured Image control for Tibia pixel art sprites
        /// </summary>
        private System.Windows.Controls.Image CreatePixelArtImage(BitmapSource source, double width, double height)
        {
            var image = new System.Windows.Controls.Image
            {
                Source = source,
                Width = width,
                Height = height,
                Stretch = Stretch.None  // Critical for pixel art - no stretching!
            };
            
            // Nearest neighbor for crisp pixel art rendering
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            
            return image;
        }

        #endregion

        #region Image Slicing Methods

        private List<ImageInfo> GetImagesInSelection(Rect selectionBounds)
        {
            var imagesInSelection = new List<ImageInfo>();
            
            foreach (UIElement child in SpriteCanvas.Children)
            {
                if (child is System.Windows.Controls.Image image && IsInteractableSpriteImage(image))
                {
                    var imageInfo = ImageInfo.FromCanvasImage(image);
                    if (imageInfo != null && imageInfo.Bounds.IntersectsWith(selectionBounds))
                    {
                        imagesInSelection.Add(imageInfo);
                    }
                }
            }
            
            return imagesInSelection;
        }

        private List<(System.Windows.Controls.Image Image, Rect Bounds, PixelSelectionMask Mask)> GetSliceTargets(Rect selectionBounds)
        {
            var targets = new List<(System.Windows.Controls.Image, Rect, PixelSelectionMask)>();

            if (HasPixelMaskSelection())
            {
                foreach (var kv in _pixelSelectionMasks)
                {
                    if (kv.Value.Count == 0 || !IsInteractableSpriteImage(kv.Key))
                        continue;
                    var info = ImageInfo.FromCanvasImage(kv.Key);
                    if (info != null)
                        targets.Add((kv.Key, info.Bounds, kv.Value));
                }
                return targets;
            }

            foreach (var info in GetImagesInSelection(selectionBounds))
                targets.Add((info.Image, info.Bounds, null));

            return targets;
        }

        private static Rect PixelMaskBoundsToCanvasRect(Rect spriteBounds, Rect pixelBounds, int pixelWidth, int pixelHeight)
        {
            if (pixelBounds.IsEmpty || pixelWidth <= 0 || pixelHeight <= 0)
                return Rect.Empty;

            double scaleX = spriteBounds.Width / pixelWidth;
            double scaleY = spriteBounds.Height / pixelHeight;
            return new Rect(
                spriteBounds.X + pixelBounds.X * scaleX,
                spriteBounds.Y + pixelBounds.Y * scaleY,
                pixelBounds.Width * scaleX,
                pixelBounds.Height * scaleY);
        }

        /// <summary>
        /// Extracts selection pixels from a sprite without mutating it.
        /// When <paramref name="cut"/> is true, also returns a punched source bitmap.
        /// </summary>
        private bool TryExtractSelectionFromSprite(
            System.Windows.Controls.Image originalImage,
            Rect imageBounds,
            Rect selectionBounds,
            PixelSelectionMask mask,
            bool cut,
            out BitmapSource extracted,
            out Rect canvasRect,
            out BitmapSource punchedSource)
        {
            extracted = null;
            canvasRect = Rect.Empty;
            punchedSource = null;

            if (originalImage?.Source is not BitmapSource)
                return false;

            using var sourceImage = ImageSharpConverter.FromBitmapSource((BitmapSource)originalImage.Source);
            if (sourceImage == null)
                return false;

            if (mask != null && mask.Count > 0)
            {
                var pixelBounds = mask.GetBounds();
                if (pixelBounds.IsEmpty)
                    return false;

                int x0 = (int)pixelBounds.X;
                int y0 = (int)pixelBounds.Y;
                int cropW = (int)pixelBounds.Width;
                int cropH = (int)pixelBounds.Height;

                using var cropped = new Image<Rgba32>(cropW, cropH);
                for (int y = 0; y < cropH; y++)
                for (int x = 0; x < cropW; x++)
                {
                    int sx = x0 + x;
                    int sy = y0 + y;
                    cropped[x, y] = mask[sx, sy]
                        ? sourceImage[sx, sy]
                        : new Rgba32(0, 0, 0, 0);
                }

                extracted = ImageSharpConverter.ToBitmapSource(cropped);
                canvasRect = PixelMaskBoundsToCanvasRect(
                    imageBounds, pixelBounds, sourceImage.Width, sourceImage.Height);

                if (cut)
                {
                    using var cutout = sourceImage.Clone();
                    for (int sy = 0; sy < mask.Height; sy++)
                    for (int sx = 0; sx < mask.Width; sx++)
                    {
                        if (mask[sx, sy])
                            cutout[sx, sy] = new Rgba32(0, 0, 0, 0);
                    }
                    punchedSource = ImageSharpConverter.ToBitmapSource(cutout);
                }

                return true;
            }

            var intersection = Rect.Intersect(imageBounds, selectionBounds);
            if (intersection.IsEmpty)
                return false;

            var cropArea = ImageSharpConverter.ToImageSharpRect(intersection, imageBounds, sourceImage.Width, sourceImage.Height);
            using (var cropped = sourceImage.Clone(ctx => ctx.Crop(cropArea)))
            {
                extracted = ImageSharpConverter.ToBitmapSource(cropped);
                canvasRect = intersection;
            }

            if (cut)
            {
                using var cutout = sourceImage.Clone();
                cutout.ProcessPixelRows(accessor =>
                {
                    for (int y = cropArea.Y; y < cropArea.Y + cropArea.Height && y < accessor.Height; y++)
                    {
                        var pixelRow = accessor.GetRowSpan(y);
                        for (int x = cropArea.X; x < cropArea.X + cropArea.Width && x < pixelRow.Length; x++)
                            pixelRow[x] = new Rgba32(0, 0, 0, 0);
                    }
                });
                punchedSource = ImageSharpConverter.ToBitmapSource(cutout);
            }

            return true;
        }

        /// <summary>
        /// Builds clipboard entries and an undoable layer command from the active selection.
        /// </summary>
        private bool TryBuildSelectionLayer(
            bool cut,
            bool createLayers,
            out List<SpriteClipboard.ClipboardSpriteData> clipboard,
            out SelectionToLayerCommand command,
            out List<System.Windows.Controls.Image> newLayers)
        {
            clipboard = new List<SpriteClipboard.ClipboardSpriteData>();
            command = null;
            newLayers = new List<System.Windows.Controls.Image>();

            if (!HasSelection())
                return false;

            Rect selectionBounds = GetSelectionBounds();
            var targets = GetSliceTargets(selectionBounds);
            if (targets.Count == 0)
                return false;

            var modifiedSprites = new List<System.Windows.Controls.Image>();
            var oldSources = new List<BitmapSource>();
            var newSources = new List<BitmapSource>();
            var pending = new List<(BitmapSource src, Rect rect)>();

            double minX = double.MaxValue;
            double minY = double.MaxValue;

            foreach (var (image, bounds, mask) in targets)
            {
                if (!TryExtractSelectionFromSprite(
                        image, bounds, selectionBounds, mask, cut,
                        out var extracted, out var canvasRect, out var punched))
                    continue;

                if (extracted == null || canvasRect.IsEmpty)
                    continue;

                pending.Add((extracted, canvasRect));
                minX = Math.Min(minX, canvasRect.X);
                minY = Math.Min(minY, canvasRect.Y);

                if (cut && punched != null && image.Source is BitmapSource oldBs)
                {
                    modifiedSprites.Add(image);
                    oldSources.Add(oldBs is WriteableBitmap wb ? new WriteableBitmap(wb) : oldBs);
                    newSources.Add(punched);
                }
            }

            if (pending.Count == 0)
                return false;

            foreach (var (src, rect) in pending)
            {
                clipboard.Add(new SpriteClipboard.ClipboardSpriteData
                {
                    ImageSource = src,
                    RelativeX = rect.X - minX,
                    RelativeY = rect.Y - minY,
                    Width = rect.Width,
                    Height = rect.Height
                });

                if (createLayers)
                {
                    var layer = CreatePixelArtImage(src, (int)Math.Max(1, Math.Round(rect.Width)), (int)Math.Max(1, Math.Round(rect.Height)));
                    SetCanvasPosition(layer, rect.X, rect.Y, clampToBounds: false);
                    newLayers.Add(layer);
                }
            }

            // Clipboard-only cut still needs an undo command for punched sources
            if (newLayers.Count > 0 || modifiedSprites.Count > 0)
            {
                command = new SelectionToLayerCommand(
                    modifiedSprites, oldSources, newSources, newLayers, cut, this);
            }

            return clipboard.Count > 0;
        }

        /// <summary>
        /// Layer via Copy (leave original) or Layer via Cut (punch hole) from the active selection.
        /// </summary>
        private void SelectionToLayer(bool cut)
        {
            if (!TryBuildSelectionLayer(cut, createLayers: true, out var clipboard, out var command, out var newLayers) ||
                command == null)
            {
                ShowNotification(!HasSelection()
                    ? "⚠️ Select an area (Select Area / Magic Wand / Pixel Rect) first"
                    : "ℹ️ No pixels found in the selection");
                return;
            }

            SpriteClipboard.SetData(clipboard);
            command.Execute();
            _undoRedoManager.AddCommand(command);

            ClearSelection();
            ClearPixelMaskSelectionOnly();
            if (_isMagicWandMode)
                ExitMagicWandMode();
            // Don't fully exit pixel-rect mode here if user toggled off — clearing mask is enough
            if (_isPixelRectSelectMode)
                ClearPixelRectPreview();

            ClearAllSelections();
            foreach (var layer in newLayers)
                AddToSelection(layer);

            ShowNotification(cut
                ? $"✂️ Layer via Cut — {newLayers.Count} layer(s) (also on clipboard)"
                : $"📄 Layer via Copy — {newLayers.Count} layer(s) (also on clipboard)");
            RefreshOnionSkin();
        }

        /// <summary>
        /// Copies or cuts the active area/pixel selection to the clipboard (no new canvas layer).
        /// </summary>
        private bool CopyOrCutSelectionToClipboard(bool cut)
        {
            if (!TryBuildSelectionLayer(cut, createLayers: false, out var clipboard, out var command, out _) ||
                clipboard.Count == 0)
                return false;

            SpriteClipboard.SetData(clipboard);

            if (cut && command != null)
            {
                command.Execute();
                _undoRedoManager.AddCommand(command);
                ClearSelection();
                ClearPixelMaskSelectionOnly();
            }

            ShowNotification(cut
                ? $"✂️ Cut selection ({clipboard.Count}) to clipboard"
                : $"📋 Copied selection ({clipboard.Count}) to clipboard");
            return true;
        }

        private List<System.Windows.Controls.Image> SliceImageByGrid(System.Windows.Controls.Image originalImage, Rect imageBounds, double gridAreaLeft, double gridAreaTop, double gridAreaWidth, double gridAreaHeight)
        {
            var slicedSprites = new List<System.Windows.Controls.Image>();
            
            try
            {
                using var sourceImage = ImageSharpConverter.FromBitmapSource((BitmapSource)originalImage.Source);
                if (sourceImage == null) return slicedSprites;

                // Calculate the range of grid cells that intersect with the image
                // Start from the grid cell that contains the image's top-left corner
                double startX = Math.Floor(imageBounds.Left / _gridWidth) * _gridWidth;
                double startY = Math.Floor(imageBounds.Top / _gridHeight) * _gridHeight;
                
                // End at the grid cell that contains the image's bottom-right corner
                double endX = Math.Ceiling(imageBounds.Right / _gridWidth) * _gridWidth;
                double endY = Math.Ceiling(imageBounds.Bottom / _gridHeight) * _gridHeight;

                // Loop through all grid cells that intersect with the image
                for (double y = startY; y < endY; y += _gridHeight)
                {
                    for (double x = startX; x < endX; x += _gridWidth)
                    {
                        var cellRect = new Rect(x, y, _gridWidth, _gridHeight);

                        // Check intersection with image
                        var intersection = Rect.Intersect(imageBounds, cellRect);
                        if (intersection.IsEmpty) continue;

                        // Convert intersection to ImageSharp rectangle (pixel coords)
                        var cropArea = ImageSharpConverter.ToImageSharpRect(intersection, imageBounds, sourceImage.Width, sourceImage.Height);

                        using var cropped = sourceImage.Clone(ctx => ctx.Crop(cropArea));

                        // Create pixel-perfect sprite using helper method
                        var croppedSprite = CreatePixelArtImage(
                            ImageSharpConverter.ToBitmapSource(cropped),
                            intersection.Width,
                            intersection.Height
                        );

                        SetCanvasPosition(croppedSprite, intersection.X, intersection.Y, clampToBounds: false);

                        SpriteCanvas.Children.Add(croppedSprite);
                        AddSpriteToList(croppedSprite);
                        slicedSprites.Add(croppedSprite);
                    }
                }

                // Remove original
                RemoveSpriteFromList(originalImage);
                SpriteCanvas.Children.Remove(originalImage);
            }
            catch (Exception ex)
            {
                ShowNotification($"Failed to slice Tibia sprite by grid: {ex.Message}");
            }
            
            return slicedSprites;
        }

        private System.Windows.Controls.Image MergeImagesInGrid(List<ImageInfo> imagesToMerge, double mergedLeft, double mergedTop, double mergedWidth, double mergedHeight)
        {
            try
            {
                if (imagesToMerge?.Count == 0) return null;

                int width = (int)mergedWidth;
                int height = (int)mergedHeight;
                var gridRect = new Rect(mergedLeft, mergedTop, mergedWidth, mergedHeight);

                // Collect ImageSharp sources, but cropped to grid
                var imageSharpImages = new List<(SixLabors.ImageSharp.Image<Rgba32> Image, SixLabors.ImageSharp.Point Position)>();

                foreach (var info in imagesToMerge)
                {
                    // Intersection of this sprite with the grid
                    var intersection = Rect.Intersect(info.Bounds, gridRect);
                    if (intersection.IsEmpty || intersection.Width <= 0 || intersection.Height <= 0)
                        continue;

                    using var src = ImageSharpConverter.ConvertImageToImageSharp(info.Image);
                    if (src == null) continue;

                    // Crop to intersection (convert to source-relative coordinates)
                    var cropArea = ImageSharpConverter.ToImageSharpRect(
                        intersection, info.Bounds, src.Width, src.Height);

                    using var cropped = src.Clone(ctx => ctx.Crop(cropArea));

                    // Convert back to new image (deep copy so we can keep it after disposal)
                    var copy = cropped.Clone();

                    // Position relative to grid
                    var pos = new SixLabors.ImageSharp.Point(
                        (int)(intersection.X - mergedLeft),
                        (int)(intersection.Y - mergedTop));

                    imageSharpImages.Add((copy, pos));
                }

                if (imageSharpImages.Count == 0) return null;

                // Create empty target canvas (grid size)
                using var mergedImageSharp = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(width, height);

                foreach (var (img, pos) in imageSharpImages)
                {
                    mergedImageSharp.Mutate(ctx => ctx.DrawImage(img, pos, 1f));
                    img.Dispose();
                }
                // Calculate the grid area bounds
                int cropX = Math.Max(0, (int)(_gridOffsetX - mergedLeft));
                int cropY = Math.Max(0, (int)(_gridOffsetY - mergedTop));
                int cropW = Math.Min((int)_gridTotalWidth, width - cropX);
                int cropH = Math.Min((int)_gridTotalHeight, height - cropY);

                var rectangle = new SixLabors.ImageSharp.Rectangle(cropX, cropY, cropW, cropH);

                using var crop = mergedImageSharp.Clone(ctx => ctx.Crop(rectangle));
                
                // Create pixel-perfect merged sprite using helper method
                var mergedImage = CreatePixelArtImage(
                    ImageSharpConverter.ToBitmapSource(crop),
                    cropW,
                    cropH
                );

                SetCanvasPosition(mergedImage, _gridOffsetX, _gridOffsetY, clampToBounds: false);

                return mergedImage;
            }
            catch (Exception ex)
            {
                ShowNotification($"Failed to merge Tibia sprites: {ex.Message}");
                return null;
            }
        }


        #endregion

        #region Tool Options Panel

        private void ShowToolOptions(UIElement content)
        {
            ToolOptionsPresenter.Content = content;
            ToolOptionsHost.Visibility = Visibility.Visible;
        }

        private void HideToolOptions()
        {
            // Keep onion options visible while onion skin is enabled
            if (_isOnionSkinEnabled && _onionSkinOptionsPanel != null)
            {
                ToolOptionsPresenter.Content = _onionSkinOptionsPanel;
                ToolOptionsHost.Visibility = Visibility.Visible;
                return;
            }

            ToolOptionsPresenter.Content = null;
            ToolOptionsHost.Visibility = Visibility.Collapsed;
        }

        #endregion

        #region Mouse Loupe Preview

        private void InitializeLoupe()
        {
            if (LoupeView == null || SpriteCanvas == null)
                return;

            _loupeBrush = new VisualBrush(SpriteCanvas)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, 1, 1),
                ViewportUnits = BrushMappingMode.RelativeToBoundingBox,
                Stretch = Stretch.Fill,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
                TileMode = TileMode.None
            };
            LoupeView.Background = _loupeBrush;
            RenderOptions.SetBitmapScalingMode(LoupeView, BitmapScalingMode.NearestNeighbor);
            RenderOptions.SetEdgeMode(LoupeView, EdgeMode.Aliased);

            ReadLoupeZoomFromCombo();
            UpdateLoupeView(new System.Windows.Point(0, 0));
        }

        private void ShowLoupeCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (LoupeHost == null)
                return;

            bool show = ShowLoupeCheckBox?.IsChecked == true;
            LoupeHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                if (_loupeBrush == null)
                    InitializeLoupe();
                if (_loupeHasPos)
                    UpdateLoupeView(_loupeLastCanvasPos);
                ShowNotification("🔍 Loupe on — follows mouse (bottom-right)");
            }
        }

        private void LoupeZoomCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;
            ReadLoupeZoomFromCombo();
            if (_loupeHasPos)
                UpdateLoupeView(_loupeLastCanvasPos);
        }

        private void ReadLoupeZoomFromCombo()
        {
            if (LoupeZoomCombo?.SelectedItem is ComboBoxItem item &&
                item.Tag is string tag &&
                double.TryParse(tag, out double z) &&
                z > 0)
            {
                _loupeZoomFactor = z;
            }
            else
            {
                _loupeZoomFactor = 4.0;
            }
        }

        private void UpdateLoupeView(System.Windows.Point canvasPos)
        {
            _loupeLastCanvasPos = canvasPos;
            _loupeHasPos = true;

            if (LoupeHost == null || LoupeHost.Visibility != Visibility.Visible || _loupeBrush == null)
                return;

            double region = LoupeViewPixelSize / Math.Max(_loupeZoomFactor, 0.001);
            _loupeBrush.Viewbox = new Rect(
                canvasPos.X - region / 2.0,
                canvasPos.Y - region / 2.0,
                region,
                region);

            if (LoupeCoordText != null)
                LoupeCoordText.Text = $"{canvasPos.X:F0}, {canvasPos.Y:F0}";
        }

        #endregion

        #region Live Composition Preview

        private void CompositionPreviewTool_Click(object sender, RoutedEventArgs e)
        {
            _isCompositionPreviewEnabled = !_isCompositionPreviewEnabled;
            if (_isCompositionPreviewEnabled)
            {
                CompositionPreviewTool.Background = Brushes.Honeydew;
                CompositionPreviewTool.BorderBrush = Brushes.SeaGreen;
                CompositionPreviewTool.BorderThickness = new Thickness(2);
                if (CompositionPreviewHost != null)
                    CompositionPreviewHost.Visibility = Visibility.Visible;
                StartCompositionPreviewTimer();
                RefreshCompositionPreview();
                ShowNotification("🧩 Composition on — Pick A/B or use Live focus");
            }
            else
            {
                CompositionPreviewTool.Background = Brushes.Transparent;
                CompositionPreviewTool.BorderBrush = Brushes.Gray;
                CompositionPreviewTool.BorderThickness = new Thickness(1);
                StopCompositionPreviewTimer();
                ExitCompositionPickMode();
                if (CompositionPreviewHost != null)
                {
                    CompositionPreviewHost.Visibility = Visibility.Collapsed;
                    CompositionPreviewHost.SetPreview(null);
                }
                ShowNotification("Composition off");
            }
        }

        private void StartCompositionPreviewTimer()
        {
            if (_compositionPreviewTimer == null)
            {
                _compositionPreviewTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(80)
                };
                _compositionPreviewTimer.Tick += (_, _) => RefreshCompositionPreview();
            }
            if (!_compositionPreviewTimer.IsEnabled)
                _compositionPreviewTimer.Start();
        }

        private void StopCompositionPreviewTimer()
        {
            if (_compositionPreviewTimer == null)
                return;
            _compositionPreviewTimer.Stop();
        }

        private void OnCompositionPickModeChanged()
        {
            if (CompositionPreviewHost?.IsPickingA == true)
                _compPickMode = CompPickMode.SlotA;
            else if (CompositionPreviewHost?.IsPickingB == true)
                _compPickMode = CompPickMode.SlotB;
            else
                _compPickMode = CompPickMode.None;

            if (_compPickMode != CompPickMode.None)
            {
                this.Cursor = Cursors.Cross;
                SpriteCanvas.Cursor = Cursors.Cross;
                ShowNotification(_compPickMode == CompPickMode.SlotA
                    ? "🧩 Click a sprite for Slot A"
                    : "🧩 Click a sprite for Slot B");
            }
            else
            {
                this.Cursor = Cursors.Arrow;
                SpriteCanvas.Cursor = Cursors.Arrow;
            }
        }

        private bool HandleCompositionPickMouseDown(MouseButtonEventArgs e, System.Windows.Point mousePos)
        {
            if (!_isCompositionPreviewEnabled || _compPickMode == CompPickMode.None)
                return false;

            var clicked = FindSpriteAtPosition(mousePos);
            if (clicked == null)
            {
                ShowNotification("⚠️ Click on a sprite to assign");
                e.Handled = true;
                return true;
            }

            if (_compPickMode == CompPickMode.SlotA)
            {
                _compSlotA = clicked;
                CompositionPreviewHost?.SetFollowFocusA(false);
                ShowNotification($"🧩 A ← {GetOnionSpriteLabel(clicked)}");
            }
            else
            {
                _compSlotB = clicked;
                CompositionPreviewHost?.SetFollowFocusB(false);
                ShowNotification($"🧩 B ← {GetOnionSpriteLabel(clicked)}");
            }

            ExitCompositionPickMode();
            RefreshCompositionPreview();
            e.Handled = true;
            return true;
        }

        private void ExitCompositionPickMode()
        {
            _compPickMode = CompPickMode.None;
            CompositionPreviewHost?.ClearPickToggles();
            this.Cursor = Cursors.Arrow;
            SpriteCanvas.Cursor = Cursors.Arrow;
        }

        private void ClearCompositionPicks()
        {
            _compSlotA = null;
            _compSlotB = null;
            ExitCompositionPickMode();
            RefreshCompositionPreview();
            ShowNotification("Composition picks cleared");
        }

        private void InvalidateCompositionSlot(System.Windows.Controls.Image sprite)
        {
            if (sprite == null)
                return;
            if (_compSlotA == sprite)
                _compSlotA = null;
            if (_compSlotB == sprite)
                _compSlotB = null;
            if (_isCompositionPreviewEnabled)
                RefreshCompositionPreview();
        }

        private void RefreshCompositionPreview()
        {
            if (!_isCompositionPreviewEnabled || CompositionPreviewHost == null)
                return;

            var slotA = ResolveCompositionSlot(followFocus: CompositionPreviewHost.FollowFocusA, manual: _compSlotA);
            var slotB = ResolveCompositionSlot(followFocus: CompositionPreviewHost.FollowFocusB, manual: _compSlotB);

            CompositionPreviewHost.SetSlotALabel(DescribeCompositionSlot(slotA, CompositionPreviewHost.FollowFocusA));
            CompositionPreviewHost.SetSlotBLabel(DescribeCompositionSlot(slotB, CompositionPreviewHost.FollowFocusB));

            var srcA = slotA?.Source as BitmapSource;
            var srcB = slotB?.Source as BitmapSource;
            if (srcA == null && srcB == null)
            {
                CompositionPreviewHost.SetPreview(null);
                return;
            }

            var composed = CompositionCompositor.Compose(
                srcA,
                srcB,
                CompositionPreviewHost.OpacityA,
                CompositionPreviewHost.OpacityB,
                CompositionPreviewHost.BlendMode,
                CompositionPreviewHost.LayoutMode,
                CompositionPreviewHost.FlipA,
                CompositionPreviewHost.FlipB);
            CompositionPreviewHost.SetPreview(composed);
        }

        private System.Windows.Controls.Image ResolveCompositionSlot(bool followFocus, System.Windows.Controls.Image manual)
        {
            if (followFocus)
            {
                var focus = GetOnionSkinPrimary();
                if (focus != null)
                    return focus;
            }

            if (manual != null && IsInteractableSpriteImage(manual))
                return manual;
            return null;
        }

        private string DescribeCompositionSlot(System.Windows.Controls.Image sprite, bool followFocus)
        {
            if (sprite == null)
                return followFocus ? "Focus (none)" : "(none)";
            string label = GetOnionSpriteLabel(sprite);
            return followFocus ? $"Live · {label}" : label;
        }

        #endregion

        #region Animation Timeline

        private void AnimationTimelineTool_Click(object sender, RoutedEventArgs e)
        {
            _isAnimationTimelineEnabled = !_isAnimationTimelineEnabled;
            if (_isAnimationTimelineEnabled)
            {
                AnimationTimelineTool.Background = Brushes.AliceBlue;
                AnimationTimelineTool.BorderBrush = Brushes.DodgerBlue;
                AnimationTimelineTool.BorderThickness = new Thickness(2);
                if (TimelineRowDefinition != null)
                    TimelineRowDefinition.Height = new GridLength(TimelineDockHeight);
                if (AnimationTimelineHost != null)
                    AnimationTimelineHost.Visibility = Visibility.Visible;
                StartTimelineLiveTimer();
                RefreshTimelinePreview();
                ShowNotification("🎞 Timeline on — Add Selected or Pick frames");
            }
            else
            {
                AnimationTimelineTool.Background = Brushes.Transparent;
                AnimationTimelineTool.BorderBrush = Brushes.Gray;
                AnimationTimelineTool.BorderThickness = new Thickness(1);
                TimelineStop();
                StopTimelineTimers();
                ExitTimelinePickMode();
                if (TimelineRowDefinition != null)
                    TimelineRowDefinition.Height = new GridLength(0);
                if (AnimationTimelineHost != null)
                {
                    AnimationTimelineHost.Visibility = Visibility.Collapsed;
                    AnimationTimelineHost.SetPreview(null);
                }
                ShowNotification("Timeline off");
            }
        }

        private void StartTimelineLiveTimer()
        {
            if (_timelineLiveTimer == null)
            {
                _timelineLiveTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(80)
                };
                _timelineLiveTimer.Tick += (_, _) => RefreshTimelinePreview();
            }
            if (!_timelineLiveTimer.IsEnabled)
                _timelineLiveTimer.Start();
        }

        private void StopTimelineTimers()
        {
            _timelineLiveTimer?.Stop();
            _timelinePlayTimer?.Stop();
            _timelinePlaying = false;
            AnimationTimelineHost?.SetPlaying(false);
        }

        private void OnTimelinePickModeChanged()
        {
            _isTimelinePicking = AnimationTimelineHost?.IsPicking == true;
            if (_isTimelinePicking)
            {
                this.Cursor = Cursors.Cross;
                SpriteCanvas.Cursor = Cursors.Cross;
                ShowNotification("🎞 Click a sprite to append to the timeline");
            }
            else
            {
                this.Cursor = Cursors.Arrow;
                SpriteCanvas.Cursor = Cursors.Arrow;
            }
        }

        private bool HandleTimelinePickMouseDown(MouseButtonEventArgs e, System.Windows.Point mousePos)
        {
            if (!_isAnimationTimelineEnabled || !_isTimelinePicking)
                return false;

            var clicked = FindSpriteAtPosition(mousePos);
            if (clicked == null)
            {
                ShowNotification("⚠️ Click on a sprite to add");
                e.Handled = true;
                return true;
            }

            TimelineAppendSprite(clicked);
            ExitTimelinePickMode();
            e.Handled = true;
            return true;
        }

        private void ExitTimelinePickMode()
        {
            _isTimelinePicking = false;
            AnimationTimelineHost?.ClearPickToggle();
            this.Cursor = Cursors.Arrow;
            SpriteCanvas.Cursor = Cursors.Arrow;
        }

        private void TimelineAddSelected()
        {
            if (AnimationTimelineHost == null)
                return;

            var selected = _selectedElements
                .OfType<System.Windows.Controls.Image>()
                .Where(IsInteractableSpriteImage)
                .OrderBy(s => Canvas.GetLeft(s))
                .ThenBy(s => Canvas.GetTop(s))
                .ToList();

            if (selected.Count == 0)
            {
                ShowNotification("⚠️ Select one or more sprites first");
                return;
            }

            if (AnimationTimelineHost.ReplaceOnAdd)
                AnimationTimelineHost.Frames.Clear();

            int added = 0;
            foreach (var sprite in selected)
            {
                if (AnimationTimelineHost.Frames.Any(f => f.Sprite == sprite))
                    continue;
                AnimationTimelineHost.Frames.Add(CreateTimelineFrameVm(sprite));
                added++;
            }

            AnimationTimelineHost.RefreshIndexLabels();
            if (AnimationTimelineHost.Frames.Count > 0 && AnimationTimelineHost.PlayheadIndex < 0)
                SetTimelinePlayhead(0, selectOnCanvas: true);
            else
                RefreshTimelinePreview();

            ShowNotification(added > 0
                ? $"🎞 Added {added} frame(s) — {AnimationTimelineHost.Frames.Count} total"
                : "ℹ️ Selected sprites already on the timeline");
        }

        private void TimelineAppendSprite(System.Windows.Controls.Image sprite)
        {
            if (AnimationTimelineHost == null || sprite == null)
                return;

            if (AnimationTimelineHost.Frames.Any(f => f.Sprite == sprite))
            {
                int existing = AnimationTimelineHost.Frames.ToList().FindIndex(f => f.Sprite == sprite);
                SetTimelinePlayhead(existing, selectOnCanvas: true);
                ShowNotification("🎞 Frame already on timeline — jumped to it");
                return;
            }

            AnimationTimelineHost.Frames.Add(CreateTimelineFrameVm(sprite));
            AnimationTimelineHost.RefreshIndexLabels();
            SetTimelinePlayhead(AnimationTimelineHost.Frames.Count - 1, selectOnCanvas: true);
            ShowNotification($"🎞 Frame + {GetOnionSpriteLabel(sprite)}");
        }

        private TimelineFrameVm CreateTimelineFrameVm(System.Windows.Controls.Image sprite)
        {
            return new TimelineFrameVm
            {
                Sprite = sprite,
                Thumbnail = sprite.Source,
                Label = GetOnionSpriteLabel(sprite),
                IndexLabel = $"{(AnimationTimelineHost?.Frames.Count ?? 0) + 1}"
            };
        }

        private void TimelineRemovePlayhead()
        {
            if (AnimationTimelineHost == null)
                return;
            int i = AnimationTimelineHost.PlayheadIndex;
            if (i < 0 || i >= AnimationTimelineHost.Frames.Count)
            {
                ShowNotification("⚠️ No playhead frame to remove");
                return;
            }

            AnimationTimelineHost.Frames.RemoveAt(i);
            AnimationTimelineHost.RefreshIndexLabels();
            if (AnimationTimelineHost.Frames.Count == 0)
            {
                AnimationTimelineHost.PlayheadIndex = -1;
                AnimationTimelineHost.SetPreview(null);
            }
            else
            {
                SetTimelinePlayhead(Math.Min(i, AnimationTimelineHost.Frames.Count - 1), selectOnCanvas: true);
            }
        }

        private void TimelineClear()
        {
            TimelineStop();
            if (AnimationTimelineHost == null)
                return;
            AnimationTimelineHost.Frames.Clear();
            AnimationTimelineHost.PlayheadIndex = -1;
            AnimationTimelineHost.SetPreview(null);
            AnimationTimelineHost.UpdateFrameCounter();
            ShowNotification("Timeline cleared");
        }

        private void OnTimelinePlayheadChangedByUser()
        {
            if (_timelineSyncingSelection || AnimationTimelineHost == null)
                return;
            int i = AnimationTimelineHost.PlayheadIndex;
            if (i < 0 || i >= AnimationTimelineHost.Frames.Count)
                return;
            // While playing, filmstrip clicks only scrub the preview — keep canvas selection for editing
            if (!_timelinePlaying)
                SelectTimelineSpriteOnCanvas(AnimationTimelineHost.Frames[i].Sprite);
            RefreshTimelinePreview();
        }

        private void SetTimelinePlayhead(int index, bool selectOnCanvas)
        {
            if (AnimationTimelineHost == null)
                return;
            if (AnimationTimelineHost.Frames.Count == 0)
            {
                AnimationTimelineHost.PlayheadIndex = -1;
                AnimationTimelineHost.SetPreview(null);
                return;
            }

            index = Math.Clamp(index, 0, AnimationTimelineHost.Frames.Count - 1);
            _timelineSyncingSelection = true;
            AnimationTimelineHost.PlayheadIndex = index;
            _timelineSyncingSelection = false;

            if (selectOnCanvas)
                SelectTimelineSpriteOnCanvas(AnimationTimelineHost.Frames[index].Sprite);

            RefreshTimelinePreview();
        }

        private void SelectTimelineSpriteOnCanvas(System.Windows.Controls.Image sprite)
        {
            if (sprite == null || !IsInteractableSpriteImage(sprite))
                return;
            ClearAllSelections();
            AddToSelection(sprite);
        }

        private void RefreshTimelinePreview()
        {
            if (!_isAnimationTimelineEnabled || AnimationTimelineHost == null)
                return;

            // Prune dead sprites and refresh thumbnails
            for (int i = AnimationTimelineHost.Frames.Count - 1; i >= 0; i--)
            {
                var frame = AnimationTimelineHost.Frames[i];
                if (frame.Sprite == null || !IsInteractableSpriteImage(frame.Sprite))
                {
                    AnimationTimelineHost.Frames.RemoveAt(i);
                    continue;
                }
                frame.Thumbnail = frame.Sprite.Source;
                frame.Label = GetOnionSpriteLabel(frame.Sprite);
            }
            AnimationTimelineHost.RefreshIndexLabels();

            int iHead = AnimationTimelineHost.PlayheadIndex;
            if (AnimationTimelineHost.Frames.Count == 0)
            {
                AnimationTimelineHost.PlayheadIndex = -1;
                AnimationTimelineHost.SetPreview(null);
                return;
            }
            if (iHead < 0 || iHead >= AnimationTimelineHost.Frames.Count)
            {
                SetTimelinePlayhead(0, selectOnCanvas: false);
                return;
            }

            AnimationTimelineHost.SetPreview(AnimationTimelineHost.Frames[iHead].Sprite?.Source);
        }

        private void TimelineTogglePlay()
        {
            if (AnimationTimelineHost == null || AnimationTimelineHost.Frames.Count == 0)
            {
                ShowNotification("⚠️ Add frames to the timeline first");
                return;
            }

            if (_timelinePlaying)
            {
                _timelinePlayTimer?.Stop();
                _timelinePlaying = false;
                AnimationTimelineHost.SetPlaying(false);
                return;
            }

            if (_timelinePlayTimer == null)
            {
                _timelinePlayTimer = new DispatcherTimer();
                _timelinePlayTimer.Tick += (_, _) => TimelinePlayTick();
            }

            UpdateTimelinePlayInterval();
            var playIndices = AnimationTimelineHost.GetPlaybackIndices();
            if (playIndices.Count == 0)
            {
                ShowNotification("⚠️ No frames to play");
                return;
            }

            // Start on current playhead if it's in the play set; otherwise first selected
            int start = AnimationTimelineHost.PlayheadIndex;
            if (!playIndices.Contains(start))
                start = playIndices[0];
            SetTimelinePlayhead(start, selectOnCanvas: false);

            _timelinePlaying = true;
            AnimationTimelineHost.SetPlaying(true);
            _timelinePlayTimer.Start();
        }

        private void TimelineStop()
        {
            _timelinePlayTimer?.Stop();
            _timelinePlaying = false;
            AnimationTimelineHost?.SetPlaying(false);
            if (AnimationTimelineHost != null && AnimationTimelineHost.Frames.Count > 0)
            {
                var playIndices = AnimationTimelineHost.GetPlaybackIndices();
                int start = playIndices.Count > 0 ? playIndices[0] : 0;
                SetTimelinePlayhead(start, selectOnCanvas: false);
            }
        }

        private void TimelineStep(int delta)
        {
            if (AnimationTimelineHost == null || AnimationTimelineHost.Frames.Count == 0)
                return;

            int i = AnimationTimelineHost.FindNextPlaybackIndex(
                AnimationTimelineHost.PlayheadIndex,
                delta > 0 ? 1 : -1);
            if (i < 0)
                return;
            SetTimelinePlayhead(i, selectOnCanvas: !_timelinePlaying);
        }

        private void TimelinePlayTick()
        {
            if (!_timelinePlaying || AnimationTimelineHost == null || AnimationTimelineHost.Frames.Count == 0)
            {
                TimelineStop();
                return;
            }

            UpdateTimelinePlayInterval();

            int next = AnimationTimelineHost.FindNextPlaybackIndex(
                AnimationTimelineHost.PlayheadIndex,
                direction: 1);

            if (next < 0)
            {
                // End of non-looping playback
                _timelinePlayTimer?.Stop();
                _timelinePlaying = false;
                AnimationTimelineHost.SetPlaying(false);
                return;
            }

            // Never steal canvas selection while playing — preview/filmstrip only
            SetTimelinePlayhead(next, selectOnCanvas: false);
        }

        private void UpdateTimelinePlayInterval()
        {
            if (_timelinePlayTimer == null || AnimationTimelineHost == null)
                return;
            double speed = Math.Max(0.1, AnimationTimelineHost.Speed);
            _timelinePlayTimer.Interval = TimeSpan.FromMilliseconds(TimelineBaseFrameMs / speed);
        }

        private void InvalidateTimelineSprite(System.Windows.Controls.Image sprite)
        {
            if (AnimationTimelineHost == null || sprite == null)
                return;
            bool removed = false;
            for (int i = AnimationTimelineHost.Frames.Count - 1; i >= 0; i--)
            {
                if (AnimationTimelineHost.Frames[i].Sprite == sprite)
                {
                    AnimationTimelineHost.Frames.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed && _isAnimationTimelineEnabled)
                RefreshTimelinePreview();
        }

        #endregion

        #region Onion Skin

        private void OnionSkinTool_Click(object sender, RoutedEventArgs e)
        {
            _isOnionSkinEnabled = !_isOnionSkinEnabled;
            if (_isOnionSkinEnabled)
            {
                OnionSkinTool.Background = Brushes.Lavender;
                OnionSkinTool.BorderBrush = Brushes.MediumPurple;
                OnionSkinTool.BorderThickness = new Thickness(2);
                ShowToolOptions(_onionSkinOptionsPanel);
                UpdateOnionAssignmentStatus();
                RefreshOnionSkin();
                ShowNotification("🧅 Onion skin on — Pick Prev/Next or use auto neighbors");
            }
            else
            {
                OnionSkinTool.Background = Brushes.Transparent;
                OnionSkinTool.BorderBrush = Brushes.Gray;
                OnionSkinTool.BorderThickness = new Thickness(1);
                ClearOnionSkinOverlays();
                ClearOnionManualNeighbors();
                _onionPickMode = OnionPickMode.None;
                if (_onionSkinOptionsPanel != null)
                {
                    _onionSkinOptionsPanel.IsPickingPrev = false;
                    _onionSkinOptionsPanel.IsPickingNext = false;
                }
                // Force-hide even though HideToolOptions would keep onion panel
                ToolOptionsPresenter.Content = null;
                ToolOptionsHost.Visibility = Visibility.Collapsed;
                this.Cursor = Cursors.Arrow;
                SpriteCanvas.Cursor = Cursors.Arrow;
                ShowNotification("Onion skin off");
            }
        }

        private void OnOnionSkinPickModeChanged()
        {
            if (_onionSkinOptionsPanel?.IsPickingPrev == true)
                _onionPickMode = OnionPickMode.Prev;
            else if (_onionSkinOptionsPanel?.IsPickingNext == true)
                _onionPickMode = OnionPickMode.Next;
            else
                _onionPickMode = OnionPickMode.None;

            if (_onionPickMode != OnionPickMode.None)
            {
                this.Cursor = Cursors.Cross;
                SpriteCanvas.Cursor = Cursors.Cross;
                ShowNotification(_onionPickMode == OnionPickMode.Prev
                    ? "🧅 Click a sprite to set as Previous"
                    : "🧅 Click a sprite to set as Next");
            }
            else
            {
                this.Cursor = Cursors.Arrow;
                SpriteCanvas.Cursor = Cursors.Arrow;
            }
        }

        private bool HandleOnionSkinPickMouseDown(MouseButtonEventArgs e, System.Windows.Point mousePos)
        {
            if (!_isOnionSkinEnabled || _onionPickMode == OnionPickMode.None)
                return false;

            var clicked = FindSpriteAtPosition(mousePos);
            if (clicked == null)
            {
                ShowNotification("⚠️ Click on a sprite to assign");
                e.Handled = true;
                return true;
            }

            if (_onionPickMode == OnionPickMode.Prev)
            {
                if (clicked == _onionManualNext)
                    _onionManualNext = null;
                _onionManualPrev = clicked;
                ShowNotification($"🧅 Prev ← {GetOnionSpriteLabel(clicked)}");
            }
            else
            {
                if (clicked == _onionManualPrev)
                    _onionManualPrev = null;
                _onionManualNext = clicked;
                ShowNotification($"🧅 Next ← {GetOnionSpriteLabel(clicked)}");
            }

            _onionPickMode = OnionPickMode.None;
            if (_onionSkinOptionsPanel != null)
            {
                _onionSkinOptionsPanel.IsPickingPrev = false;
                _onionSkinOptionsPanel.IsPickingNext = false;
            }
            this.Cursor = Cursors.Arrow;
            SpriteCanvas.Cursor = Cursors.Arrow;

            UpdateOnionAssignmentStatus();
            RefreshOnionSkin();
            e.Handled = true;
            return true;
        }

        private void ClearOnionManualNeighbors()
        {
            _onionManualPrev = null;
            _onionManualNext = null;
            _onionPickMode = OnionPickMode.None;
            if (_onionSkinOptionsPanel != null)
            {
                _onionSkinOptionsPanel.IsPickingPrev = false;
                _onionSkinOptionsPanel.IsPickingNext = false;
            }
            UpdateOnionAssignmentStatus();
            RefreshOnionSkin();
            ShowNotification("Onion picks cleared — using auto neighbors");
        }

        private void UpdateOnionAssignmentStatus()
        {
            if (_onionSkinOptionsPanel == null)
                return;

            bool hasManual = _onionManualPrev != null || _onionManualNext != null;
            if (!hasManual)
            {
                _onionSkinOptionsPanel.SetAssignmentStatus("Auto neighbors", false);
                return;
            }

            string prev = _onionManualPrev != null ? GetOnionSpriteLabel(_onionManualPrev) : "auto";
            string next = _onionManualNext != null ? GetOnionSpriteLabel(_onionManualNext) : "auto";
            _onionSkinOptionsPanel.SetAssignmentStatus($"Prev: {prev}  |  Next: {next}", true);
        }

        private string GetOnionSpriteLabel(System.Windows.Controls.Image sprite)
        {
            var item = FindSpriteItemByImage(sprite);
            if (item != null && !string.IsNullOrWhiteSpace(item.Name))
                return item.Name;
            return $"({Canvas.GetLeft(sprite):F0},{Canvas.GetTop(sprite):F0})";
        }

        private void ClearOnionSkinOverlays()
        {
            foreach (var overlay in _onionSkinOverlays)
                SpriteCanvas.Children.Remove(overlay);
            _onionSkinOverlays.Clear();
            _onionPrevGhost = null;
            _onionNextGhost = null;
            _onionPrevMarker = null;
            _onionNextMarker = null;
        }

        /// <summary>
        /// Moves existing ghosts to follow the focused sprite (cheap; used while dragging).
        /// </summary>
        private void RepositionOnionSkinOverlays()
        {
            if (!_isOnionSkinEnabled || _onionSkinOverlays.Count == 0)
                return;

            var primary = GetOnionSkinPrimary();
            if (primary == null)
            {
                ClearOnionSkinOverlays();
                return;
            }

            var (left, top) = GetCanvasPosition(primary);

            if (_onionPrevGhost != null)
            {
                Canvas.SetLeft(_onionPrevGhost, left);
                Canvas.SetTop(_onionPrevGhost, top);
            }
            if (_onionNextGhost != null)
            {
                Canvas.SetLeft(_onionNextGhost, left);
                Canvas.SetTop(_onionNextGhost, top);
            }
            if (_onionPrevMarker != null)
            {
                Canvas.SetLeft(_onionPrevMarker, left - _onionPrevMarker.Width - 1);
                Canvas.SetTop(_onionPrevMarker, top);
            }
            if (_onionNextMarker != null && _onionNextGhost != null)
            {
                Canvas.SetLeft(_onionNextMarker, left + _onionNextGhost.Width + 1);
                Canvas.SetTop(_onionNextMarker, top);
            }
        }

        /// <summary>
        /// Rebuilds prev/next ghosts stacked on the focused sprite.
        /// </summary>
        private void RefreshOnionSkin()
        {
            ClearOnionSkinOverlays();
            if (!_isOnionSkinEnabled)
                return;

            var primary = GetOnionSkinPrimary();
            if (primary == null || primary.Source is not BitmapSource)
                return;

            GetOnionSkinNeighbors(primary, out var prev, out var next);

            bool showPrev = _onionSkinOptionsPanel?.ShowPrevious ?? true;
            bool showNext = _onionSkinOptionsPanel?.ShowNext ?? true;
            bool tint = _onionSkinOptionsPanel?.UseTint ?? true;
            double opacity = (_onionSkinOptionsPanel?.OpacityPercent ?? 35) / 100.0;

            var (left, top) = GetCanvasPosition(primary);

            if (showPrev && prev?.Source is BitmapSource prevSrc)
                AddOnionGhost(prevSrc, left, top, opacity, tint, isPrevious: true);

            if (showNext && next?.Source is BitmapSource nextSrc)
                AddOnionGhost(nextSrc, left, top, opacity, tint, isPrevious: false);
        }

        private System.Windows.Controls.Image GetOnionSkinPrimary()
        {
            for (int i = _selectedElements.Count - 1; i >= 0; i--)
            {
                if (_selectedElements[i] is System.Windows.Controls.Image img && IsInteractableSpriteImage(img))
                    return img;
            }
            return null;
        }

        private void GetOnionSkinNeighbors(
            System.Windows.Controls.Image primary,
            out System.Windows.Controls.Image prev,
            out System.Windows.Controls.Image next)
        {
            prev = null;
            next = null;

            // Manual picks win when set (and still valid / not the focus frame)
            if (_onionManualPrev != null &&
                IsInteractableSpriteImage(_onionManualPrev) &&
                _onionManualPrev != primary)
            {
                prev = _onionManualPrev;
            }

            if (_onionManualNext != null &&
                IsInteractableSpriteImage(_onionManualNext) &&
                _onionManualNext != primary)
            {
                next = _onionManualNext;
            }

            // Fill any missing side from auto neighbors
            if (prev != null && next != null)
                return;

            var selected = _selectedElements
                .OfType<System.Windows.Controls.Image>()
                .Where(IsInteractableSpriteImage)
                .ToList();

            List<System.Windows.Controls.Image> sequence;
            if (selected.Count >= 2)
            {
                sequence = selected
                    .OrderBy(s => Canvas.GetLeft(s))
                    .ThenBy(s => Canvas.GetTop(s))
                    .ToList();
            }
            else
            {
                sequence = _spriteItems
                    .Where(i => i.Image != null && IsInteractableSpriteImage(i.Image))
                    .Select(i => i.Image)
                    .ToList();
            }

            int index = sequence.IndexOf(primary);
            if (index < 0)
                return;

            if (prev == null && index > 0)
                prev = sequence[index - 1];
            if (next == null && index < sequence.Count - 1)
                next = sequence[index + 1];
        }

        private void AddOnionGhost(
            BitmapSource source,
            double left,
            double top,
            double opacity,
            bool tint,
            bool isPrevious)
        {
            BitmapSource display = source;
            if (tint)
            {
                // Cyan = prev, orange = next
                var tintColor = isPrevious
                    ? System.Windows.Media.Color.FromRgb(0x40, 0xC4, 0xFF)
                    : System.Windows.Media.Color.FromRgb(0xFF, 0x8A, 0x40);
                display = CreateTintedBitmap(source, tintColor) ?? source;
            }

            var ghost = new System.Windows.Controls.Image
            {
                Source = display,
                Width = source.PixelWidth,
                Height = source.PixelHeight,
                Stretch = Stretch.None,
                Opacity = opacity,
                IsHitTestVisible = false,
                Tag = OnionSkinTag,
                SnapsToDevicePixels = true
            };
            RenderOptions.SetBitmapScalingMode(ghost, BitmapScalingMode.NearestNeighbor);
            Canvas.SetLeft(ghost, left);
            Canvas.SetTop(ghost, top);
            Panel.SetZIndex(ghost, OnionSkinZIndex + (isPrevious ? 0 : 1));
            SpriteCanvas.Children.Add(ghost);
            _onionSkinOverlays.Add(ghost);

            if (isPrevious)
                _onionPrevGhost = ghost;
            else
                _onionNextGhost = ghost;

            // Tiny edge marker so prev/next stay distinguishable when tint is off
            var marker = new System.Windows.Shapes.Rectangle
            {
                Width = Math.Max(2, 4 / Math.Max(_zoomFactor, 0.001)),
                Height = source.PixelHeight,
                Fill = isPrevious
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x40, 0xC4, 0xFF))
                    : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x8A, 0x40)),
                Opacity = Math.Min(1.0, opacity + 0.25),
                IsHitTestVisible = false,
                Tag = OnionSkinTag
            };
            Canvas.SetLeft(marker, isPrevious ? left - marker.Width - 1 : left + source.PixelWidth + 1);
            Canvas.SetTop(marker, top);
            Panel.SetZIndex(marker, OnionSkinZIndex + 2);
            SpriteCanvas.Children.Add(marker);
            _onionSkinOverlays.Add(marker);

            if (isPrevious)
                _onionPrevMarker = marker;
            else
                _onionNextMarker = marker;
        }

        private static BitmapSource CreateTintedBitmap(BitmapSource source, System.Windows.Media.Color tint)
        {
            try
            {
                var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                int w = converted.PixelWidth;
                int h = converted.PixelHeight;
                int stride = w * 4;
                var pixels = new byte[stride * h];
                converted.CopyPixels(pixels, stride, 0);

                for (int i = 0; i < pixels.Length; i += 4)
                {
                    byte a = pixels[i + 3];
                    if (a == 0)
                        continue;

                    // Keep luminance-ish structure; blend toward tint
                    pixels[i] = (byte)((pixels[i] * 2 + tint.B * 3) / 5);     // B
                    pixels[i + 1] = (byte)((pixels[i + 1] * 2 + tint.G * 3) / 5); // G
                    pixels[i + 2] = (byte)((pixels[i + 2] * 2 + tint.R * 3) / 5); // R
                }

                var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
                wb.WritePixels(new Int32Rect(0, 0, w, h), pixels, stride, 0);
                wb.Freeze();
                return wb;
            }
            catch
            {
                return null;
            }
        }

        #endregion

        #region Toolbox Event Handlers

        /// <summary>
        /// Deselects all active tools and resets their visual states
        /// </summary>
        private void DeselectAllTools()
        {
            // Exit selection mode
            if (_isSelectionMode)
            {
                _isSelectionMode = false;
                SelectAreaTool.Background = Brushes.Transparent;
                SelectAreaTool.BorderBrush = Brushes.Gray;
                SelectAreaTool.BorderThickness = new Thickness(1);
                
                if (_selectionRectangle != null)
                {
                    _selectionRectangle.Visibility = Visibility.Collapsed;
                }
            }

            // Exit magic wand mode
            if (_isMagicWandMode)
            {
                ExitMagicWandMode();
            }

            if (_isPixelRectSelectMode)
            {
                ExitPixelRectSelectMode();
            }

            // Exit eyedropper mode
            if (_isEyedropperMode)
            {
                ExitEyedropperMode();
            }

            // Exit brush mode
            if (_brushMode)
            {
                _brushMode = false;
                BrushTool.Background = Brushes.Transparent;
                BrushTool.BorderBrush = Brushes.Gray;
                BrushTool.BorderThickness = new Thickness(1);
            }

            // Exit boundary mirror mode
            if (_isBoundaryMirrorMode)
            {
                ExitBoundaryMirrorMode();
            }

            if (_isAlignContentMode)
            {
                ExitAlignContentMode();
            }

            if (_isIslandSplitMode)
            {
                ExitIslandSplitMode();
            }

            // Reset cursor to default for both UserControl and Canvas
            this.Cursor = Cursors.Arrow;
            SpriteCanvas.Cursor = Cursors.Arrow;

            HideToolOptions();
            RefreshSpriteCanvasHandles();
        }

        private void SelectAreaTool_Click(object sender, RoutedEventArgs e)
        {
            // Toggle selection mode
            _isSelectionMode = !_isSelectionMode;
            
            if (_isSelectionMode)
            {
                // Deselect all other tools first
                DeselectAllTools();
                
                // Re-enable selection mode
                _isSelectionMode = true;
                
                // Enter selection mode
                SelectAreaTool.Background = Brushes.LightBlue;
                SelectAreaTool.BorderBrush = Brushes.Blue;
                SelectAreaTool.BorderThickness = new Thickness(2);
                
                // Change cursor to crosshair for both UserControl and Canvas
                this.Cursor = Cursors.Cross;
                SpriteCanvas.Cursor = Cursors.Cross;

                ClearSpriteCanvasHandles();
                
                ShowNotification("📐 Click and drag to select an area");
            }
            else
            {
                // Exit selection mode
                SelectAreaTool.Background = Brushes.Transparent;
                SelectAreaTool.BorderBrush = Brushes.Gray;
                SelectAreaTool.BorderThickness = new Thickness(1);
                
                // Reset cursor for both UserControl and Canvas
                this.Cursor = Cursors.Arrow;
                SpriteCanvas.Cursor = Cursors.Arrow;
                
                // Hide selection rectangle
                if (_selectionRectangle != null)
                {
                    _selectionRectangle.Visibility = Visibility.Collapsed;
                    StopMarchingAntsAnimation();
                }
                ClearSelectionHandles();
                UpdateSelectionSizeDisplay();
                RefreshSpriteCanvasHandles();
                
                ShowNotification("📐 Selection mode OFF");
            }
        }

        private void BoundaryMirrorTool_Click(object sender, RoutedEventArgs e)
        {
            _isBoundaryMirrorMode = !_isBoundaryMirrorMode;
            if (_isBoundaryMirrorMode)
            {
                DeselectAllTools();
                _isBoundaryMirrorMode = true;
                BoundaryMirrorTool.Background = Brushes.LightSkyBlue;
                BoundaryMirrorTool.BorderBrush = Brushes.LightSkyBlue;
                BoundaryMirrorTool.BorderThickness = new Thickness(1);
                SpriteCanvas.Cursor = Cursors.Cross;
                ClearSpriteCanvasHandles();

                if (_selectedElements.OfType<System.Windows.Controls.Image>().Any())
                {
                    SelectSpriteForBoundaryMirror(_selectedElements.OfType<System.Windows.Controls.Image>().First());
                }
                else
                {
                    ShowNotification("ℹ️ Click a sprite to set up boundary mirror/slice");
                }
            }
            else
            {
                ExitBoundaryMirrorMode();
            }
        }

        private void SelectSpriteForBoundaryMirror(System.Windows.Controls.Image sprite)
        {
            _boundaryMirrorSelectedSprite = sprite;
            var bounds = GetElementBounds(sprite);

            // Show bounding box
            _boundaryMirrorBoundingBox.Visibility = Visibility.Visible;
            Canvas.SetLeft(_boundaryMirrorBoundingBox, bounds.X);
            Canvas.SetTop(_boundaryMirrorBoundingBox, bounds.Y);
            _boundaryMirrorBoundingBox.Width = bounds.Width;
            _boundaryMirrorBoundingBox.Height = bounds.Height;

            // Place vertices on opposite corners (top-left and bottom-right)
            _boundaryMirrorVertex1.Visibility = Visibility.Visible;
            _boundaryMirrorVertex2.Visibility = Visibility.Visible;
            SetEllipseCenter(_boundaryMirrorVertex1, new System.Windows.Point(bounds.Left, bounds.Top));
            SetEllipseCenter(_boundaryMirrorVertex2, new System.Windows.Point(bounds.Right, bounds.Bottom));

            // Show buttons and angle display
            _boundaryMirrorSliceButton.Visibility = Visibility.Visible;
            _boundaryMirrorMirrorButton.Visibility = Visibility.Visible;
            _boundaryMirrorAngleDisplay.Visibility = Visibility.Visible;

            UpdateBoundaryMirrorOverlays();
        }

        private static void SetEllipseCenter(System.Windows.Shapes.Ellipse ellipse, System.Windows.Point center)
        {
            double left = center.X - ellipse.Width / 2.0;
            double top = center.Y - ellipse.Height / 2.0;
            Canvas.SetLeft(ellipse, left);
            Canvas.SetTop(ellipse, top);
        }

        private System.Windows.Point GetEllipseCenter(System.Windows.Shapes.Ellipse ellipse)
        {
            return new System.Windows.Point(Canvas.GetLeft(ellipse) + ellipse.Width / 2.0, Canvas.GetTop(ellipse) + ellipse.Height / 2.0);
        }

        private void HandleBoundaryMirrorVertexDragging(System.Windows.Point mousePos)
        {
            if (_boundaryMirrorSelectedSprite == null) return;
            var bounds = GetElementBounds(_boundaryMirrorSelectedSprite);

            // Constrain to edges
            System.Windows.Point constrained = ConstrainPointToRectEdges(mousePos, bounds);

            // If Shift is held, snap the axis angle to nearest 5° by moving the dragged vertex
            bool snapAngle = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            if (snapAngle)
            {
                var stationary = _isDraggingBoundaryVertex1 ? GetEllipseCenter(_boundaryMirrorVertex2) : GetEllipseCenter(_boundaryMirrorVertex1);
                double angleRad = Math.Atan2(constrained.Y - stationary.Y, constrained.X - stationary.X);
                double angleDeg = angleRad * 180.0 / Math.PI;
                double snappedDeg = Math.Round(angleDeg / 5.0) * 5.0;
                double snappedRad = snappedDeg * Math.PI / 180.0;
                var snappedPoint = GetNearestLineRectIntersection(bounds, stationary, snappedRad, constrained);
                if (snappedPoint.HasValue)
                {
                    constrained = snappedPoint.Value;
                }
            }

            if (_isDraggingBoundaryVertex1)
            {
                SetEllipseCenter(_boundaryMirrorVertex1, constrained);
            }
            else if (_isDraggingBoundaryVertex2)
            {
                SetEllipseCenter(_boundaryMirrorVertex2, constrained);
            }

            UpdateBoundaryMirrorOverlays();
        }

        private static System.Windows.Point? GetNearestLineRectIntersection(Rect rect, System.Windows.Point origin, double angleRad, System.Windows.Point preferNear)
        {
            double vx = Math.Cos(angleRad);
            double vy = Math.Sin(angleRad);
            const double eps = 1e-9;
            var intersections = new List<System.Windows.Point>(4);

            // Intersect with x = rect.Left and x = rect.Right
            if (Math.Abs(vx) > eps)
            {
                double tL = (rect.Left - origin.X) / vx;
                double yL = origin.Y + tL * vy;
                if (yL >= rect.Top - eps && yL <= rect.Bottom + eps)
                    intersections.Add(new System.Windows.Point(rect.Left, Math.Max(rect.Top, Math.Min(rect.Bottom, yL))));

                double tR = (rect.Right - origin.X) / vx;
                double yR = origin.Y + tR * vy;
                if (yR >= rect.Top - eps && yR <= rect.Bottom + eps)
                    intersections.Add(new System.Windows.Point(rect.Right, Math.Max(rect.Top, Math.Min(rect.Bottom, yR))));
            }

            // Intersect with y = rect.Top and y = rect.Bottom
            if (Math.Abs(vy) > eps)
            {
                double tT = (rect.Top - origin.Y) / vy;
                double xT = origin.X + tT * vx;
                if (xT >= rect.Left - eps && xT <= rect.Right + eps)
                    intersections.Add(new System.Windows.Point(Math.Max(rect.Left, Math.Min(rect.Right, xT)), rect.Top));

                double tB = (rect.Bottom - origin.Y) / vy;
                double xB = origin.X + tB * vx;
                if (xB >= rect.Left - eps && xB <= rect.Right + eps)
                    intersections.Add(new System.Windows.Point(Math.Max(rect.Left, Math.Min(rect.Right, xB)), rect.Bottom));
            }

            if (intersections.Count == 0)
                return null;

            // De-duplicate close points (corner cases)
            var unique = new List<System.Windows.Point>();
            foreach (var p in intersections)
            {
                bool dup = false;
                foreach (var q in unique)
                {
                    if ((p - q).Length < 0.5)
                    {
                        dup = true; break;
                    }
                }
                if (!dup) unique.Add(p);
            }

            // Choose the intersection nearest to the preferred (current constrained) point
            System.Windows.Point best = unique[0];
            double bestD2 = (best - preferNear).LengthSquared;
            for (int i = 1; i < unique.Count; i++)
            {
                double d2 = (unique[i] - preferNear).LengthSquared;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = unique[i];
                }
            }
            return best;
        }

        private static System.Windows.Point ConstrainPointToRectEdges(System.Windows.Point p, Rect rect)
        {
            // Snap to the closest edge of the rectangle
            double leftDist = Math.Abs(p.X - rect.Left);
            double rightDist = Math.Abs(p.X - rect.Right);
            double topDist = Math.Abs(p.Y - rect.Top);
            double bottomDist = Math.Abs(p.Y - rect.Bottom);

            double min = Math.Min(Math.Min(leftDist, rightDist), Math.Min(topDist, bottomDist));
            if (min == leftDist) return new System.Windows.Point(rect.Left, Math.Clamp(p.Y, rect.Top, rect.Bottom));
            if (min == rightDist) return new System.Windows.Point(rect.Right, Math.Clamp(p.Y, rect.Top, rect.Bottom));
            if (min == topDist) return new System.Windows.Point(Math.Clamp(p.X, rect.Left, rect.Right), rect.Top);
            return new System.Windows.Point(Math.Clamp(p.X, rect.Left, rect.Right), rect.Bottom);
        }

        private void UpdateBoundaryMirrorOverlays()
        {
            if (_boundaryMirrorSelectedSprite == null) return;
            var p1 = GetEllipseCenter(_boundaryMirrorVertex1);
            var p2 = GetEllipseCenter(_boundaryMirrorVertex2);

            // Update axis line
            _boundaryMirrorAxisLine.Visibility = Visibility.Visible;
            _boundaryMirrorAxisLine.X1 = p1.X;
            _boundaryMirrorAxisLine.Y1 = p1.Y;
            _boundaryMirrorAxisLine.X2 = p2.X;
            _boundaryMirrorAxisLine.Y2 = p2.Y;

            // Compute angle
            double angleRad = Math.Atan2(p2.Y - p1.Y, p2.X - p1.X);
            double angleDeg = angleRad * 180.0 / Math.PI;
            _boundaryMirrorAngleText.Text = $"{angleDeg:F1}°";

            // Position angle display outside the bounding box to the right
            var mid = new System.Windows.Point((p1.X + p2.X) / 2.0, (p1.Y + p2.Y) / 2.0);
            var boundsOuter = GetElementBounds(_boundaryMirrorSelectedSprite);
            double angleLeft = boundsOuter.Right + 8;
            double angleTop = boundsOuter.Top + 52; // below buttons
            Canvas.SetLeft(_boundaryMirrorAngleDisplay, angleLeft);
            Canvas.SetTop(_boundaryMirrorAngleDisplay, angleTop);

            // Update direction arrow: triangle perpendicular to axis at midpoint
            var dir = new System.Windows.Point(Math.Cos(angleRad), Math.Sin(angleRad));
            var normal = new System.Windows.Point(-dir.Y, dir.X); // rotate 90°
            double size = Math.Max(8, 16 / _zoomFactor);
            var tip = new System.Windows.Point(mid.X + normal.X * size * _boundaryMirrorDirection, mid.Y + normal.Y * size * _boundaryMirrorDirection);
            var baseLeft = new System.Windows.Point(mid.X + (-dir.X * size / 2.0), mid.Y + (-dir.Y * size / 2.0));
            var baseRight = new System.Windows.Point(mid.X + (dir.X * size / 2.0), mid.Y + (dir.Y * size / 2.0));
            _boundaryMirrorDirectionArrow.Points = new PointCollection { tip, baseLeft, baseRight };
            _boundaryMirrorDirectionArrow.Visibility = Visibility.Visible;

            // Position action buttons outside bounding box (top-right), stacked
            var bounds = GetElementBounds(_boundaryMirrorSelectedSprite);
            Canvas.SetLeft(_boundaryMirrorSliceButton, bounds.Right + 8);
            Canvas.SetTop(_boundaryMirrorSliceButton, bounds.Top + 0);
            Canvas.SetLeft(_boundaryMirrorMirrorButton, bounds.Right + 8);
            Canvas.SetTop(_boundaryMirrorMirrorButton, bounds.Top + 26);

            UpdateBoundaryMirrorZoomStyling();
        }

        private void PerformBoundarySlice()
        {
            if (_boundaryMirrorSelectedSprite == null) return;
            var sprite = _boundaryMirrorSelectedSprite;
            var bounds = GetElementBounds(sprite);
            var p1 = GetEllipseCenter(_boundaryMirrorVertex1);
            var p2 = GetEllipseCenter(_boundaryMirrorVertex2);

            // Convert line to sprite-local coordinates
            var localP1 = new System.Windows.Point(p1.X - bounds.X, p1.Y - bounds.Y);
            var localP2 = new System.Windows.Point(p2.X - bounds.X, p2.Y - bounds.Y);

            // Slice bitmap into two by a line (set pixels on one side transparent and clone for the other)
            var originalBitmap = sprite.Source as BitmapSource;
            if (originalBitmap == null) return;

            using var img = ImageSharpConverter.FromBitmapSource(originalBitmap);
            if (img == null) return;

            // Create two images: side A keeps pixels where (point-line) has sign >=0, side B for <=0
            var imgA = img.Clone();
            var imgB = img.Clone();

            double ax = localP1.X, ay = localP1.Y, bx = localP2.X, by = localP2.Y;
            double nx = by - ay; // normal vector (perp)
            double ny = -(bx - ax);

            for (int y = 0; y < img.Height; y++)
            {
                for (int x = 0; x < img.Width; x++)
                {
                    double rx = x - ax;
                    double ry = y - ay;
                    double d = rx * nx + ry * ny; // signed distance proxy
                    if (d >= 0)
                    {
                        // keep in A, clear in B
                        var pb = imgB[x, y];
                        pb.A = 0; pb.R = 0; pb.G = 0; pb.B = 0;
                        imgB[x, y] = pb;
                    }
                    else
                    {
                        // keep in B, clear in A
                        var pa = imgA[x, y];
                        pa.A = 0; pa.R = 0; pa.G = 0; pa.B = 0;
                        imgA[x, y] = pa;
                    }
                }
            }

            var bmpA = ImageSharpConverter.ToBitmapSource(imgA);
            var bmpB = ImageSharpConverter.ToBitmapSource(imgB);

            // Create two new sprites positioned at original
            var spriteA = new System.Windows.Controls.Image { Source = bmpA, Width = sprite.Width, Height = sprite.Height, Stretch = Stretch.Fill };
            var spriteB = new System.Windows.Controls.Image { Source = bmpB, Width = sprite.Width, Height = sprite.Height, Stretch = Stretch.Fill };
            Canvas.SetLeft(spriteA, bounds.Left);
            Canvas.SetTop(spriteA, bounds.Top);
            Canvas.SetLeft(spriteB, bounds.Left);
            Canvas.SetTop(spriteB, bounds.Top);

            // Remove original
            RemoveSpriteFromList(sprite);
            SpriteCanvas.Children.Remove(sprite);

            // Add slices
            SpriteCanvas.Children.Add(spriteA);
            AddSpriteToList(spriteA);
            SpriteCanvas.Children.Add(spriteB);
            AddSpriteToList(spriteB);

            // Undo command tracks removal of original and addition of slices
            _undoRedoManager.AddCommand(new SliceSpriteCommand(sprite, new List<System.Windows.Controls.Image> { spriteA, spriteB }, this));

            ShowNotification("✂️ Sliced sprite into 2 pieces");
        }

        private void PerformBoundaryMirror()
        {
            if (_boundaryMirrorSelectedSprite == null) return;
            var sprite = _boundaryMirrorSelectedSprite;
            var bounds = GetElementBounds(sprite);
            var p1 = GetEllipseCenter(_boundaryMirrorVertex1);
            var p2 = GetEllipseCenter(_boundaryMirrorVertex2);
            var localP1 = new System.Windows.Point(p1.X - bounds.X, p1.Y - bounds.Y);
            var localP2 = new System.Windows.Point(p2.X - bounds.X, p2.Y - bounds.Y);

            var originalBitmap = sprite.Source as BitmapSource;
            if (originalBitmap == null) return;
            using var img = ImageSharpConverter.FromBitmapSource(originalBitmap);
            if (img == null) return;

            // Build mirrored image of the selected side: reflect points over the axis line
            double ax = localP1.X, ay = localP1.Y, bx = localP2.X, by = localP2.Y;
            double vx = bx - ax, vy = by - ay;
            double vLen2 = vx * vx + vy * vy;
            if (vLen2 < 1e-6) return;
            double nx = by - ay;
            double ny = -(bx - ax);

            // First pass: compute output extents to avoid clipping
            int minX = 0, minY = 0, maxX = img.Width - 1, maxY = img.Height - 1;
            for (int y = 0; y < img.Height; y++)
            {
                for (int x = 0; x < img.Width; x++)
                {
                    double rx = x - ax;
                    double ry = y - ay;
                    double d = rx * nx + ry * ny;
                    bool onSelectedSide = (_boundaryMirrorDirection >= 0) ? d >= 0 : d <= 0;
                    if (onSelectedSide)
                    {
                        double t = (rx * vx + ry * vy) / vLen2;
                        double projx = ax + t * vx;
                        double projy = ay + t * vy;
                        double mx = 2 * projx - (ax + rx);
                        double my = 2 * projy - (ay + ry);
                        int sx = (int)Math.Round(mx);
                        int sy = (int)Math.Round(my);
                        if (sx < minX) minX = sx;
                        if (sy < minY) minY = sy;
                        if (sx > maxX) maxX = sx;
                        if (sy > maxY) maxY = sy;
                    }
                }
            }

            int newW = maxX - minX + 1;
            int newH = maxY - minY + 1;
            if (newW <= 0 || newH <= 0) return;
            var result = new SixLabors.ImageSharp.Image<Rgba32>(newW, newH);

            // Second pass: render destination-to-source to avoid collisions/holes
            int offX = -minX;
            int offY = -minY;
            for (int dy = 0; dy < newH; dy++)
            {
                for (int dx = 0; dx < newW; dx++)
                {
                    // Destination local coordinate in original image space
                    double px = dx - offX;
                    double py = dy - offY;

                    // Determine which side of the line this dest pixel lies on
                    double rdx = px - ax;
                    double rdy = py - ay;
                    double d = rdx * nx + rdy * ny;
                    bool onSelectedSide = (_boundaryMirrorDirection >= 0) ? d >= 0 : d <= 0;

                    double srcx, srcy;
                    if (onSelectedSide)
                    {
                        // Keep selected side original
                        srcx = px;
                        srcy = py;
                    }
                    else
                    {
                        // Mirror selected side to the other side
                        double t = (rdx * vx + rdy * vy) / vLen2;
                        double projx = ax + t * vx;
                        double projy = ay + t * vy;
                        srcx = 2 * projx - px;
                        srcy = 2 * projy - py;
                    }

                    int sx = (int)Math.Round(srcx);
                    int sy = (int)Math.Round(srcy);
                    if (sx >= 0 && sx < img.Width && sy >= 0 && sy < img.Height)
                    {
                        result[dx, dy] = img[sx, sy];
                    }
                    else
                    {
                        // Outside original bounds → transparent
                        var p = result[dx, dy];
                        p.A = 0; p.R = 0; p.G = 0; p.B = 0;
                        result[dx, dy] = p;
                    }
                }
            }

            var mirrored = ImageSharpConverter.ToBitmapSource(result);
            var newSprite = new System.Windows.Controls.Image { Source = mirrored, Width = newW, Height = newH, Stretch = Stretch.Fill };
            Canvas.SetLeft(newSprite, bounds.Left + minX);
            Canvas.SetTop(newSprite, bounds.Top + minY);
            SpriteCanvas.Children.Add(newSprite);
            AddSpriteToList(newSprite);

            // Track with undo as an AddSpriteCommand
            var addCmd = new AddSpriteCommand(newSprite, string.Empty, this);
            _undoRedoManager.AddCommand(addCmd);

            ShowNotification("🪞 Created mirrored sprite");
        }

        private void UpdateBoundaryMirrorZoomStyling()
        {
            double stroke = Math.Max(0.5, 1.5 / _zoomFactor);
            if (_boundaryMirrorBoundingBox != null) _boundaryMirrorBoundingBox.StrokeThickness = stroke;
            if (_boundaryMirrorAxisLine != null) _boundaryMirrorAxisLine.StrokeThickness = stroke;
            if (_boundaryMirrorVertex1 != null)
            {
                double s = Math.Max(6, 12 / _zoomFactor);
                _boundaryMirrorVertex1.Width = s;
                _boundaryMirrorVertex1.Height = s;
            }
            if (_boundaryMirrorVertex2 != null)
            {
                double s = Math.Max(6, 12 / _zoomFactor);
                _boundaryMirrorVertex2.Width = s;
                _boundaryMirrorVertex2.Height = s;
            }
            if (_boundaryMirrorAngleText != null)
            {
                _boundaryMirrorAngleText.FontSize = Math.Max(9, 12 / _zoomFactor);
            }
        }

        private void MagicWandTool_Click(object sender, RoutedEventArgs e)
        {
            // Toggle magic wand mode
            _isMagicWandMode = !_isMagicWandMode;
            
            if (_isMagicWandMode)
            {
                // Deselect all other tools first
                DeselectAllTools();
                
                // Re-enable magic wand mode
                _isMagicWandMode = true;
                
                // Enter magic wand mode
                MagicWandTool.Background = Brushes.LightGreen;
                MagicWandTool.BorderBrush = Brushes.Green;
                MagicWandTool.BorderThickness = new Thickness(2);
                
                // Change cursor to crosshair for both UserControl and Canvas
                this.Cursor = Cursors.Cross;
                SpriteCanvas.Cursor = Cursors.Cross;

                ShowToolOptions(_magicWandOptionsPanel);
                
                ShowNotification("🪄 Click a sprite to select similar pixels (Shift: add, Alt: subtract)");
            }
            else
            {
                ExitMagicWandMode();
            }
        }

        private void ExitMagicWandMode()
        {
            _isMagicWandMode = false;
            _selectedSpriteForMagicWand = null;
            _selectedPixels.Clear();
            ClearWandHoverPreview();
            _isDraggingMagicWandSelection = false;
            _pixelDragOriginalOverlayPositions.Clear();
            
            // Reset button appearance
            MagicWandTool.Background = Brushes.Transparent;
            MagicWandTool.BorderBrush = Brushes.Gray;
            MagicWandTool.BorderThickness = new Thickness(1);
            
            // Reset cursor for both UserControl and Canvas
            this.Cursor = Cursors.Arrow;
            SpriteCanvas.Cursor = Cursors.Arrow;
            
            // Clear any selection rectangle
            if (_selectionRectangle != null)
            {
                _selectionRectangle.Visibility = Visibility.Collapsed;
                StopMarchingAntsAnimation();
            }
            ClearSelectionHandles();
            UpdateSelectionSizeDisplay();
            
            // Clear free-form selection overlay
            ClearFreeFormSelection();

            HideToolOptions();
        }

        private void PixelRectSelectTool_Click(object sender, RoutedEventArgs e)
        {
            _isPixelRectSelectMode = !_isPixelRectSelectMode;
            if (_isPixelRectSelectMode)
            {
                DeselectAllTools();
                _isPixelRectSelectMode = true;
                PixelRectSelectTool.Background = Brushes.LightSkyBlue;
                PixelRectSelectTool.BorderBrush = Brushes.DeepSkyBlue;
                PixelRectSelectTool.BorderThickness = new Thickness(2);
                this.Cursor = Cursors.Cross;
                SpriteCanvas.Cursor = Cursors.Cross;
                ShowToolOptions(_pixelRectSelectOptionsPanel);
                ShowNotification("▭ Drag on a sprite to select a pixel rectangle");
            }
            else
            {
                ExitPixelRectSelectMode();
            }
        }

        private void ExitPixelRectSelectMode()
        {
            _isPixelRectSelectMode = false;
            _isDrawingPixelRect = false;
            _pixelRectSprite = null;
            ClearPixelRectPreview();
            ClearPixelMaskSelectionOnly();
            PixelRectSelectTool.Background = Brushes.Transparent;
            PixelRectSelectTool.BorderBrush = Brushes.Gray;
            PixelRectSelectTool.BorderThickness = new Thickness(1);
            this.Cursor = Cursors.Arrow;
            SpriteCanvas.Cursor = Cursors.Arrow;
            HideToolOptions();
        }

        private void EyedropperTool_Click(object sender, RoutedEventArgs e)
        {
            // Toggle eyedropper mode
            _isEyedropperMode = !_isEyedropperMode;
            
            if (_isEyedropperMode)
            {
                // Deselect all other tools first
                DeselectAllTools();
                
                // Re-enable eyedropper mode
                _isEyedropperMode = true;
                
                // Enter eyedropper mode
                EyedropperTool.Background = Brushes.LightCoral;
                EyedropperTool.BorderBrush = Brushes.Red;
                EyedropperTool.BorderThickness = new Thickness(2);
                
                // Change cursor to crosshair for both UserControl and Canvas
                this.Cursor = Cursors.Cross;
                SpriteCanvas.Cursor = Cursors.Cross;
                
                ShowNotification("🎨 Click on a pixel to sample its color");
            }
            else
            {
                ExitEyedropperMode();
            }
        }

        private void ExitBoundaryMirrorMode()
        {
            _isBoundaryMirrorMode = false;
            BoundaryMirrorTool.Background = Brushes.Transparent;
            BoundaryMirrorTool.BorderBrush = Brushes.Gray;
            BoundaryMirrorTool.BorderThickness = new Thickness(1);
            SpriteCanvas.Cursor = Cursors.Arrow;
            ClearBoundaryMirrorOverlays();
            RefreshSpriteCanvasHandles();
        }

        private void ClearBoundaryMirrorOverlays()
        {
            _boundaryMirrorSelectedSprite = null;
            if (_boundaryMirrorBoundingBox != null) _boundaryMirrorBoundingBox.Visibility = Visibility.Collapsed;
            if (_boundaryMirrorVertex1 != null) _boundaryMirrorVertex1.Visibility = Visibility.Collapsed;
            if (_boundaryMirrorVertex2 != null) _boundaryMirrorVertex2.Visibility = Visibility.Collapsed;
            if (_boundaryMirrorAxisLine != null) _boundaryMirrorAxisLine.Visibility = Visibility.Collapsed;
            if (_boundaryMirrorDirectionArrow != null) _boundaryMirrorDirectionArrow.Visibility = Visibility.Collapsed;
            if (_boundaryMirrorSliceButton != null) _boundaryMirrorSliceButton.Visibility = Visibility.Collapsed;
            if (_boundaryMirrorMirrorButton != null) _boundaryMirrorMirrorButton.Visibility = Visibility.Collapsed;
            if (_boundaryMirrorAngleDisplay != null) _boundaryMirrorAngleDisplay.Visibility = Visibility.Collapsed;
        }

        private void ExitEyedropperMode()
        {
            _isEyedropperMode = false;
            
            // Reset button appearance
            EyedropperTool.Background = Brushes.Transparent;
            EyedropperTool.BorderBrush = Brushes.Gray;
            EyedropperTool.BorderThickness = new Thickness(1);
            
            // Reset cursor for both UserControl and Canvas
            this.Cursor = Cursors.Arrow;
            SpriteCanvas.Cursor = Cursors.Arrow;
        }

        private void SliceSelectionTool_Click(object sender, RoutedEventArgs e)
        {
            // Shift = Layer via Copy (keep original). Default = Layer via Cut (punch hole).
            bool copy = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            SelectionToLayer(cut: !copy);
        }

        #region Opaque Island Split

        private void IslandSplitTool_Click(object sender, RoutedEventArgs e)
        {
            if (_isIslandSplitMode)
            {
                ExitIslandSplitMode();
                return;
            }

            DeselectAllTools();
            _isIslandSplitMode = true;
            IslandSplitTool.Background = Brushes.Honeydew;
            IslandSplitTool.BorderBrush = Brushes.Teal;
            IslandSplitTool.BorderThickness = new Thickness(2);
            ShowToolOptions(_islandSplitOptionsPanel);
            _islandSplitOptionsPanel?.SetStatus("Select sheet(s), then Detect");
            ShowNotification("🧩 Island detect — select a spritesheet, Detect, click boxes to toggle, Extract");
        }

        private void ExitIslandSplitMode()
        {
            _isIslandSplitMode = false;
            ClearIslandOverlays();
            IslandSplitTool.Background = Brushes.Transparent;
            IslandSplitTool.BorderBrush = Brushes.Gray;
            IslandSplitTool.BorderThickness = new Thickness(1);
            HideToolOptions();
            _islandSplitOptionsPanel?.SetStatus("Select a sheet, then Detect");
        }

        private bool HandleIslandOverlayMouseDown(MouseButtonEventArgs e)
        {
            if (!_isIslandSplitMode)
                return false;

            var src = e.Source as FrameworkElement;
            if (src?.Tag as string != IslandOverlayTag)
                return false;

            var item = _islandPreviews.FirstOrDefault(p => p.Overlay == src);
            if (item == null)
                return false;

            item.Keep = !item.Keep;
            StyleIslandOverlay(item);
            UpdateIslandStatus();
            e.Handled = true;
            return true;
        }

        private void DetectOpaqueIslands()
        {
            if (!_isIslandSplitMode)
                IslandSplitTool_Click(null, null);

            ClearIslandOverlays();

            var targets = _selectedElements
                .OfType<System.Windows.Controls.Image>()
                .Where(IsInteractableSpriteImage)
                .ToList();

            if (targets.Count == 0)
            {
                ShowNotification("⚠️ Select one or more spritesheets first");
                _islandSplitOptionsPanel?.SetStatus("No selection");
                return;
            }

            var options = _islandSplitOptionsPanel?.BuildDetectOptions() ?? new OpaqueIslandDetectOptions();
            int total = 0;

            foreach (var sprite in targets)
            {
                if (sprite.Source is not BitmapSource bs)
                    continue;

                using var image = ImageSharpConverter.FromBitmapSource(bs);
                if (image == null)
                    continue;

                var islands = OpaqueIslandDetector.Detect(image, options);
                foreach (var island in islands)
                {
                    var item = new IslandPreviewItem
                    {
                        SourceSprite = sprite,
                        Island = island,
                        Keep = true
                    };
                    item.Overlay = CreateIslandOverlay(sprite, island, item);
                    _islandPreviews.Add(item);
                    total++;
                }
            }

            UpdateIslandStatus();
            ShowNotification(total > 0
                ? $"🧩 Found {total} island(s) — click boxes to exclude, then Extract"
                : "ℹ️ No opaque islands found (try lowering Min px)");
        }

        private System.Windows.Shapes.Rectangle CreateIslandOverlay(
            System.Windows.Controls.Image sprite,
            OpaqueIsland island,
            IslandPreviewItem item)
        {
            var (left, top) = GetCanvasPosition(sprite);
            var (dispW, dispH) = GetElementSize(sprite);
            double pw = sprite.Source is BitmapSource bs ? bs.PixelWidth : dispW;
            double ph = sprite.Source is BitmapSource bs2 ? bs2.PixelHeight : dispH;
            double scaleX = dispW / Math.Max(pw, 1);
            double scaleY = dispH / Math.Max(ph, 1);

            var rect = new System.Windows.Shapes.Rectangle
            {
                Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 0, 200, 120)),
                StrokeThickness = CanvasStrokeForScreenPixels(1.25),
                Tag = IslandOverlayTag,
                Cursor = Cursors.Hand,
                IsHitTestVisible = true
            };
            StyleIslandOverlay(item, rect);

            Canvas.SetLeft(rect, left + island.MinX * scaleX);
            Canvas.SetTop(rect, top + island.MinY * scaleY);
            rect.Width = Math.Max(1, island.Width * scaleX);
            rect.Height = Math.Max(1, island.Height * scaleY);
            Panel.SetZIndex(rect, IslandOverlayZIndex);
            SpriteCanvas.Children.Add(rect);
            return rect;
        }

        private void StyleIslandOverlay(IslandPreviewItem item, System.Windows.Shapes.Rectangle rect = null)
        {
            rect ??= item.Overlay;
            if (rect == null)
                return;
            if (item.Keep)
            {
                rect.Stroke = Brushes.LimeGreen;
                rect.Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(45, 0, 220, 120));
            }
            else
            {
                rect.Stroke = Brushes.Gray;
                rect.Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(30, 120, 120, 120));
            }
            rect.StrokeThickness = CanvasStrokeForScreenPixels(1.25);
            rect.StrokeDashArray = item.Keep ? null : CanvasDashForScreenPixels(3, 2);
        }

        private void ClearIslandOverlays()
        {
            foreach (var item in _islandPreviews)
            {
                if (item.Overlay != null)
                    SpriteCanvas.Children.Remove(item.Overlay);
            }
            _islandPreviews.Clear();
        }

        private void SetAllIslandKeep(bool keep)
        {
            foreach (var item in _islandPreviews)
            {
                item.Keep = keep;
                StyleIslandOverlay(item);
            }
            UpdateIslandStatus();
        }

        private void UpdateIslandStatus()
        {
            int keep = _islandPreviews.Count(i => i.Keep);
            _islandSplitOptionsPanel?.SetStatus(
                _islandPreviews.Count == 0
                    ? "Select sheet(s), then Detect"
                    : $"{keep} / {_islandPreviews.Count} selected for extract");
        }

        private void ExtractOpaqueIslands()
        {
            var kept = _islandPreviews.Where(i => i.Keep).ToList();
            if (kept.Count == 0)
            {
                ShowNotification("⚠️ No islands selected — Detect first, or click boxes to include");
                return;
            }

            int padding = _islandSplitOptionsPanel?.IslandPadding ?? 0;
            bool removeSource = _islandSplitOptionsPanel?.RemoveSource == true;

            var newLayers = new List<System.Windows.Controls.Image>();
            var sourcesTouched = new HashSet<System.Windows.Controls.Image>();

            foreach (var group in kept.GroupBy(i => i.SourceSprite))
            {
                var sprite = group.Key;
                if (sprite?.Source is not BitmapSource)
                    continue;

                using var image = ImageSharpConverter.FromBitmapSource((BitmapSource)sprite.Source);
                if (image == null)
                    continue;

                var (left, top) = GetCanvasPosition(sprite);
                var (dispW, dispH) = GetElementSize(sprite);
                double scaleX = dispW / Math.Max(image.Width, 1);
                double scaleY = dispH / Math.Max(image.Height, 1);

                sourcesTouched.Add(sprite);

                foreach (var item in group)
                {
                    using var cropped = OpaqueIslandDetector.Extract(image, item.Island, padding);
                    var bmp = ImageSharpConverter.ToBitmapSource(cropped);
                    var layer = CreatePixelArtImage(bmp, bmp.PixelWidth, bmp.PixelHeight);
                    layer.OpacityMask = null;

                    double canvasX = left + (item.Island.MinX - padding) * scaleX;
                    double canvasY = top + (item.Island.MinY - padding) * scaleY;
                    if (!removeSource)
                        canvasX += dispW + 8;

                    SetCanvasPosition(layer, canvasX, canvasY, clampToBounds: false);
                    newLayers.Add(layer);
                }
            }

            if (newLayers.Count == 0)
            {
                ShowNotification("⚠️ Extract produced no sprites");
                return;
            }

            if (removeSource)
            {
                var sources = sourcesTouched.ToList();
                var bitmaps = new List<BitmapSource>();
                var layouts = new List<(double Left, double Top, double Width, double Height, int Z)>();
                var names = new List<string>();

                foreach (var sprite in sources)
                {
                    bitmaps.Add(sprite.Source as BitmapSource);
                    layouts.Add((
                        Canvas.GetLeft(sprite),
                        Canvas.GetTop(sprite),
                        sprite.Width,
                        sprite.Height,
                        Panel.GetZIndex(sprite)));
                    var item = FindSpriteItemByImage(sprite);
                    names.Add(item?.Name);
                }

                var cmd = new IslandExtractCommand(sources, bitmaps, layouts, names, newLayers, this);
                cmd.Execute();
                _undoRedoManager.AddCommand(cmd);
            }
            else
            {
                var cmd = new SelectionToLayerCommand(
                    new List<System.Windows.Controls.Image>(),
                    new List<BitmapSource>(),
                    new List<BitmapSource>(),
                    newLayers,
                    isCut: false,
                    this);
                cmd.Execute();
                _undoRedoManager.AddCommand(cmd);
            }

            ClearIslandOverlays();
            UpdateIslandStatus();
            ClearAllSelections();
            foreach (var layer in newLayers)
                AddToSelection(layer);

            ShowNotification($"🧩 Extracted {newLayers.Count} island(s)");
        }

        #endregion

        private void GridSliceTool_Click(object sender, RoutedEventArgs e)
        {
            // Calculate the grid area bounds
            double gridAreaLeft = _gridOffsetX;
            double gridAreaTop = _gridOffsetY;
            double gridAreaWidth = _gridTotalWidth;
            double gridAreaHeight = _gridTotalHeight;

            Rect gridArea = new Rect(gridAreaLeft, gridAreaTop, gridAreaWidth, gridAreaHeight);

            // Find all images in the grid area
            var imagesToSlice = new List<ImageInfo>();
            foreach (UIElement child in SpriteCanvas.Children)
            {
                if (child is not System.Windows.Controls.Image image || !IsInteractableSpriteImage(image))
                    continue;

                double left = Canvas.GetLeft(image);
                double top = Canvas.GetTop(image);
                double width = image.Width;
                double height = image.Height;
                Rect imageBounds = new Rect(left, top, width, height);

                if (imageBounds.IntersectsWith(gridArea))
                    imagesToSlice.Add(new ImageInfo(image, imageBounds));
            }

            if (imagesToSlice.Count == 0)
            {
                ShowNotification("ℹ️ No images found in the grid area");
                return;
            }

            // Track all slices for undo
            var allSlicedSprites = new List<System.Windows.Controls.Image>();

            // Slice each image by grid cells
            foreach (var imageInfo in imagesToSlice)
            {
                var slices = SliceImageByGrid(imageInfo.Image, imageInfo.Bounds, gridAreaLeft, gridAreaTop, gridAreaWidth, gridAreaHeight);
                allSlicedSprites.AddRange(slices);
            }

            // Create undo command for grid slice
            if (allSlicedSprites.Count > 0 && imagesToSlice.Count > 0)
            {
                // Use the first original as the representative (for simplicity, we could enhance this)
                // For grid slice, we'll use the SliceSpriteCommand for each original
                // But since we can have multiple originals, let's create commands for each
                foreach (var imageInfo in imagesToSlice)
                {
                    var slicesForThis = allSlicedSprites.Where(s => 
                        Canvas.GetLeft(s) >= imageInfo.Bounds.Left - 1 && 
                        Canvas.GetTop(s) >= imageInfo.Bounds.Top - 1).ToList();
                    
                    if (slicesForThis.Count > 0)
                    {
                        var command = new SliceSpriteCommand(imageInfo.Image, slicesForThis, this);
                        _undoRedoManager.AddCommand(command);
                    }
                }
            }

            ShowNotification($"✂️ Sliced {imagesToSlice.Count} Tibia sprite(s) into {allSlicedSprites.Count} grid cells");
        }

        private void MergeTool_Click(object sender, RoutedEventArgs e)
        {
            // Calculate the grid area bounds
            double gridAreaLeft = _gridOffsetX;
            double gridAreaTop = _gridOffsetY;
            double gridAreaWidth = _gridTotalWidth;
            double gridAreaHeight = _gridTotalHeight;

            // Find all images that intersect with the grid area
            var imagesToMerge = new List<ImageInfo>();
            var imagesToDelete = new List<ImageInfo>();
            Rect gridArea = new Rect(gridAreaLeft, gridAreaTop, gridAreaWidth, gridAreaHeight);
            
            foreach (UIElement child in SpriteCanvas.Children)
            {
                if (child is System.Windows.Controls.Image image && child != _selectionRectangle)
                {
                    double left = Canvas.GetLeft(image);
                    double top = Canvas.GetTop(image);
                    double width = image.Width;
                    double height = image.Height;
                    
                    Rect imageBounds = new Rect(left, top, width, height);
                    
                    // Check if image intersects with the grid area (for merging)
                    if (imageBounds.IntersectsWith(gridArea))
                    {
                        imagesToMerge.Add(new ImageInfo(image, imageBounds));
                        
                        // Check if image is fully contained within the grid area (for deletion)
                        if (gridArea.Contains(imageBounds))
                        {
                            imagesToDelete.Add(new ImageInfo(image, imageBounds));
                        }
                    }
                }
            }

            if (imagesToMerge.Count == 0)
            {
                ShowNotification("ℹ️ No images found in the grid area to merge");
                return;
            }

            // Calculate the bounds that encompass all images within the grid area
            var allBounds = imagesToMerge.Select(info => info.Bounds);
            double minX = allBounds.Min(b => b.Left);
            double minY = allBounds.Min(b => b.Top);
            double maxX = allBounds.Max(b => b.Right);
            double maxY = allBounds.Max(b => b.Bottom);
            
            double mergedWidth = maxX - minX;
            double mergedHeight = maxY - minY;

            // Merge all images into one
            System.Windows.Controls.Image mergedImage = MergeImagesInGrid(imagesToMerge, minX, minY, mergedWidth, mergedHeight);
            
             if (mergedImage != null)
             {
                 // Get the list of original images that will be deleted
                 var originalsToDelete = imagesToDelete.Select(info => info.Image).ToList();
                 
                 // Remove only images that are fully contained within the grid area
                 foreach (var imageInfo in imagesToDelete)
                 {
                     RemoveSpriteFromList(imageInfo.Image);
                     SpriteCanvas.Children.Remove(imageInfo.Image);
                 }

                 // Add the merged image
                 SpriteCanvas.Children.Add(mergedImage);
                 AddSpriteToList(mergedImage);

                 // Create undo command for merge operation
                 if (originalsToDelete.Count > 0)
                 {
                     var command = new MergeSpritesCommand(originalsToDelete, mergedImage, this);
                     _undoRedoManager.AddCommand(command);
                 }

                string message = $"Merged {imagesToMerge.Count} sprite(s) into one image.";
                if (imagesToDelete.Count < imagesToMerge.Count)
                {
                    message += $" {imagesToMerge.Count - imagesToDelete.Count} sprite(s) partially outside grid area were kept.";
                }
                ShowNotification(message);
            }
        }

        private bool _brushMode = false;
        private System.Windows.Media.Color? _currentBrushColor = null; // null = transparent/eraser mode

        private void BrushTool_Click(object sender, RoutedEventArgs e)
        {
            _brushMode = !_brushMode;
            
            if (_brushMode)
            {
                // Deselect all other tools first
                DeselectAllTools();
                
                // Re-enable brush mode
                _brushMode = true;
                
                // Enter brush mode with visual feedback
                BrushTool.Background = Brushes.LightBlue;
                BrushTool.BorderBrush = Brushes.Blue;
                BrushTool.BorderThickness = new Thickness(2);
                this.Cursor = Cursors.Cross; // Change cursor to crosshair
                SpriteCanvas.Cursor = Cursors.Cross;
                
                string mode = (_currentBrushColor.HasValue && _currentBrushColor.Value.A > 0) ? 
                    $"painting with {_currentBrushColor.Value}" : "eraser (transparent)";
                ShowNotification($"🖌️ Brush mode ON - {mode}.");
            }
            else
            {
                // Exit brush mode
                BrushTool.Background = Brushes.Transparent;
                BrushTool.BorderBrush = Brushes.Gray;
                BrushTool.BorderThickness = new Thickness(1);
                this.Cursor = Cursors.Arrow; // Reset cursor
                SpriteCanvas.Cursor = Cursors.Arrow;
                ShowNotification("🖌️ Brush mode OFF");
            }
        }

        private void BrushColorPicker_SelectedColorChanged(object sender, RoutedPropertyChangedEventArgs<System.Windows.Media.Color?> e)
        {
            if (e.NewValue.HasValue)
            {
                _currentBrushColor = e.NewValue.Value;
                
                if (_brushMode)
                {
                    string colorInfo = _currentBrushColor.Value.A == 0 ? 
                        "Eraser (transparent)" : 
                        $"Color: {_currentBrushColor.Value}";
                    ShowNotification($"🎨 {colorInfo}");
                }
            }
        }

        private void ApplyBrush(System.Windows.Point clickPosition)
        {
            // Find the sprite at the click position
            var clickedSprite = SpriteCanvas.Children.OfType<System.Windows.Controls.Image>()
                .FirstOrDefault(img =>
                {
                    var bounds = GetElementBounds(img);
                    return bounds.Contains(clickPosition);
                });

            if (clickedSprite == null)
            {
                ShowNotification("⚠️ No sprite at this position");
                return;
            }

            try
            {
                // Capture state BEFORE modification for undo
                var originalSource = clickedSprite.Source as BitmapSource;
                
                // Convert current image to ImageSharp
                using var image = ImageSharpConverter.FromBitmapSource(originalSource);
                if (image == null) return;

                // Calculate click position relative to sprite
                var spriteBounds = GetElementBounds(clickedSprite);
                double relativeX = clickPosition.X - spriteBounds.Left;
                double relativeY = clickPosition.Y - spriteBounds.Top;

                // Convert to pixel coordinates
                int pixelX = (int)((relativeX / spriteBounds.Width) * image.Width);
                int pixelY = (int)((relativeY / spriteBounds.Height) * image.Height);

                // Brush size: single pixel for precise Tibia pixel art editing
                // Apply color or transparency to the exact pixel clicked
                image.ProcessPixelRows(accessor =>
                {
                    if (pixelY >= 0 && pixelY < accessor.Height)
                    {
                        var row = accessor.GetRowSpan(pixelY);
                        if (pixelX >= 0 && pixelX < row.Length)
                        {
                            if (_currentBrushColor.HasValue)
                            {
                                // Paint with selected color
                                var color = _currentBrushColor.Value;
                                row[pixelX] = new SixLabors.ImageSharp.PixelFormats.Rgba32(
                                    color.R, color.G, color.B, color.A);
                            }
                            else
                            {
                                // Eraser mode - make transparent
                                row[pixelX] = new SixLabors.ImageSharp.PixelFormats.Rgba32(0, 0, 0, 0);
                            }
                        }
                    }
                });

                // Update sprite source
                var newSource = ImageSharpConverter.ToBitmapSource(image);
                clickedSprite.Source = newSource;
                
                // Create undo command for this brush stroke
                var command = new BrushPixelCommand(clickedSprite, originalSource, newSource);
                _undoRedoManager.AddCommand(command);
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ Brush error: {ex.Message}");
            }
        }

        private void DeleteTool_Click(object sender, RoutedEventArgs e)
        {
            if (HasPixelMaskSelection())
            {
                DeleteMaskedPixels();
                return;
            }

            if (_selectedElements.Count == 0)
            {
                ShowNotification("⚠️ No objects selected. Please select objects to delete");
                return;
            }

            // Filter out invalid selections
            var validElements = _selectedElements.Where(el => 
                !(el is System.Windows.Shapes.Rectangle) && 
                el != _selectionRectangle).ToList();

            if (validElements.Count == 0)
            {
                ShowNotification("⚠️ Cannot delete grid guides or selection elements");
                return;
            }

            // Confirm deletion
            string message = validElements.Count == 1 ? 
                "Are you sure you want to delete the selected object?" : 
                $"Are you sure you want to delete {validElements.Count} selected objects?";
                
            MessageBoxResult result = MessageBox.Show(message, "Confirm Delete", 
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            
             if (result == MessageBoxResult.Yes)
             {
                 // Create delete command (captures state before deletion)
                 var deleteCommand = new DeleteSpritesCommand(validElements, this);
                 
                 // Remove all selected elements from canvas and sprite list
                 foreach (var element in validElements)
                 {
                     // Remove from sprite list if it's an image
                     if (element is System.Windows.Controls.Image image)
                     {
                         RemoveSpriteFromList(image);
                     }
                     
                     SpriteCanvas.Children.Remove(element);
                 }
                 
                 // Clear all selections
                 ClearAllSelections();
                 
                 // Add to undo history (already executed)
                 _undoRedoManager.AddCommand(deleteCommand);
                 
                 string successMessage = validElements.Count == 1 ? 
                     "Object deleted successfully." : 
                     $"{validElements.Count} objects deleted successfully.";
                     
                 ShowNotification($"🗑️ {successMessage}");
             }
        }

        private void ExportTool_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElements.Count == 0)
            {
                ShowNotification("⚠️ No objects selected. Please select objects to export");
                return;
            }

            // Filter to only Image elements
            var imageElements = _selectedElements.OfType<System.Windows.Controls.Image>().ToList();
            
            if (imageElements.Count == 0)
            {
                ShowNotification("⚠️ Only image objects can be exported");
                return;
            }

            // Unified export method handles both single and multiple images
            ExportImages(imageElements);
        }

        private void UndoTool_Click(object sender, RoutedEventArgs e)
        {
            PerformUndo();
        }

        private void RedoTool_Click(object sender, RoutedEventArgs e)
        {
            PerformRedo();
        }

        private void ExportImages(List<System.Windows.Controls.Image> images)
        {
            if (images.Count == 0) return;

            try
            {
                if (images.Count == 1)
                {
                    // Single image export - use file dialog
                    var saveDialog = new SaveFileDialog
            {
                Title = "Export Selected Object",
                Filter = "PNG Files (*.png)|*.png|BMP Files (*.bmp)|*.bmp|All Files (*.*)|*.*",
                DefaultExt = "png",
                FileName = "exported_sprite"
            };

            if (saveDialog.ShowDialog() == true)
            {
                        var image = images[0];
                        if (image.Source is BitmapSource bitmapSource)
                        {
                            // Properly dispose ImageSharp image after saving
                            using var imageSharp = ImageSharpConverter.FromBitmapSource(bitmapSource);
                            ImageSharpConverter.SaveImage(imageSharp, saveDialog.FileName);
                    ShowNotification($"💾 Tibia sprite exported successfully");
                }
                        else
                {
                    ShowNotification("❌ No image data found in selected object");
                }
            }
        }
                else
        {
                    // Multiple images export - use folder dialog
            var folderDialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Select folder to export images to",
                ShowNewFolderButton = true
            };

            if (folderDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                        // Export multiple images with proper memory management
                        int exportedCount = 0;
                        foreach (var img in images.Where(img => img.Source is BitmapSource))
                        {
                            var filePath = System.IO.Path.Combine(folderDialog.SelectedPath, $"exported_sprite_{exportedCount + 1}.png");
                            using var imageSharp = ImageSharpConverter.FromBitmapSource((BitmapSource)img.Source);
                            ImageSharpConverter.SaveImage(imageSharp, filePath);
                            exportedCount++;
                        }

                    ShowNotification($"💾 {exportedCount} Tibia sprite(s) exported successfully");
                }
                }
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ Error exporting objects: {ex.Message}");
            }
        }

        #endregion

        #region Alignment Tools

        private void AlignCenterTool_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElements.Count < 2)
            {
                ShowNotification("⚠️ Please select at least 2 objects to align");
                return;
            }

            // Calculate the center position using helper methods
            double minLeft = double.MaxValue;
            double maxRight = double.MinValue;
            
            foreach (var element in _selectedElements)
            {
                var (left, _) = GetCanvasPosition(element);
                var (width, _) = element is FrameworkElement fe ? GetElementSize(fe) : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);
                
                minLeft = Math.Min(minLeft, left);
                maxRight = Math.Max(maxRight, left + width);
            }
            
            double centerX = (minLeft + maxRight) / 2;

            // Align all objects to the center
            foreach (var element in _selectedElements)
            {
                var (_, top) = GetCanvasPosition(element);
                var (width, _) = element is FrameworkElement fe ? GetElementSize(fe) : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);
                SetCanvasPosition(element, centerX - width / 2, top, clampToBounds: false);
                UpdateSelectionBorder(element);
            }
        }

        private void AlignMiddleTool_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElements.Count < 2)
            {
                ShowNotification("⚠️ Please select at least 2 objects to align");
                return;
            }

            // Calculate the middle position using helper methods
            double minTop = double.MaxValue;
            double maxBottom = double.MinValue;
            
            foreach (var element in _selectedElements)
            {
                var (_, top) = GetCanvasPosition(element);
                var (_, height) = element is FrameworkElement fe ? GetElementSize(fe) : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);
                
                minTop = Math.Min(minTop, top);
                maxBottom = Math.Max(maxBottom, top + height);
            }
            
            double middleY = (minTop + maxBottom) / 2;

            // Align all objects to the middle
            foreach (var element in _selectedElements)
            {
                var (left, _) = GetCanvasPosition(element);
                var (_, height) = element is FrameworkElement fe ? GetElementSize(fe) : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);
                SetCanvasPosition(element, left, middleY - height / 2, clampToBounds: false);
                UpdateSelectionBorder(element);
            }
        }

        private void DistributeHorizontalTool_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElements.Count < 3)
            {
                ShowNotification("⚠️ Please select at least 3 objects to distribute");
                return;
            }

            // Sort elements by their current X position using helper method
            var sortedElements = _selectedElements.OrderBy(el => GetCanvasPosition(el).x).ToList();
            
            // Calculate the distance between the first two objects using helper methods
            var (firstX, _) = GetCanvasPosition(sortedElements[0]);
            var (secondX, _) = GetCanvasPosition(sortedElements[1]);
            var (firstWidth, _) = sortedElements[0] is FrameworkElement fe0 ? GetElementSize(fe0) : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);
            var (secondWidth, _) = sortedElements[1] is FrameworkElement fe1 ? GetElementSize(fe1) : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);
            
            // Distance between centers of first two objects
            double firstCenter = firstX + firstWidth / 2;
            double secondCenter = secondX + secondWidth / 2;
            double spacing = secondCenter - firstCenter;

            // Distribute elements using the same spacing as first two objects
            for (int i = 0; i < sortedElements.Count; i++)
            {
                var element = sortedElements[i];
                var (_, currentY) = GetCanvasPosition(element);
                var (width, _) = element is FrameworkElement fe ? GetElementSize(fe) : (DEFAULT_ELEMENT_SIZE, DEFAULT_ELEMENT_SIZE);
                
                double newX = firstCenter + (i * spacing);
                
                // Center the element on the calculated position
                SetCanvasPosition(element, newX - width / 2, currentY, clampToBounds: false);
                UpdateSelectionBorder(element);
            }
        }

        private void DistributeVerticalTool_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElements.Count < 3)
            {
                ShowNotification("⚠️ Please select at least 3 objects to distribute");
                return;
            }

            // Sort elements by their current Y position
            var sortedElements = _selectedElements.OrderBy(el => Canvas.GetTop(el)).ToList();
            
            // Calculate the distance between the first two objects
            double firstY = Canvas.GetTop(sortedElements[0]);
            double secondY = Canvas.GetTop(sortedElements[1]);
            double firstHeight = sortedElements[0] is FrameworkElement firstElement ? firstElement.ActualHeight : 32;
            double secondHeight = sortedElements[1] is FrameworkElement secondElement ? secondElement.ActualHeight : 32;
            
            // Distance between centers of first two objects
            double firstCenter = firstY + firstHeight / 2;
            double secondCenter = secondY + secondHeight / 2;
            double spacing = secondCenter - firstCenter;

            // Distribute elements using the same spacing as first two objects
            for (int i = 0; i < sortedElements.Count; i++)
            {
                var element = sortedElements[i];
                double newY = firstCenter + (i * spacing);
                
                // Center the element on the calculated position
                double height = element is FrameworkElement currentElement ? currentElement.ActualHeight : 32;
                Canvas.SetTop(element, newY - height / 2);
                UpdateSelectionBorder(element);
            }
        }

        private void AlignContentTool_Click(object sender, RoutedEventArgs e)
        {
            _isAlignContentMode = !_isAlignContentMode;
            if (_isAlignContentMode)
            {
                DeselectAllTools();
                _isAlignContentMode = true;

                AlignContentTool.Background = Brushes.LightBlue;
                AlignContentTool.BorderBrush = Brushes.DodgerBlue;
                AlignContentTool.BorderThickness = new Thickness(2);

                ShowToolOptions(_alignContentOptionsPanel);
                ApplyAlignContent();
            }
            else
            {
                ExitAlignContentMode();
            }
        }

        private void ExitAlignContentMode()
        {
            _isAlignContentMode = false;
            _isPickingContentPivot = false;
            if (_alignContentOptionsPanel != null)
                _alignContentOptionsPanel.IsPickingPivot = false;

            AlignContentTool.Background = Brushes.Transparent;
            AlignContentTool.BorderBrush = Brushes.Gray;
            AlignContentTool.BorderThickness = new Thickness(1);
            this.Cursor = Cursors.Arrow;
            SpriteCanvas.Cursor = Cursors.Arrow;
            ClearContentPivot();
            HideToolOptions();
        }

        private void OnAlignContentPickPivotChanged()
        {
            _isPickingContentPivot = _alignContentOptionsPanel?.IsPickingPivot == true;
            if (_isPickingContentPivot)
            {
                this.Cursor = Cursors.Cross;
                SpriteCanvas.Cursor = Cursors.Cross;
                ShowNotification("🎯 Click a landmark on a frame to set the pivot");
            }
            else
            {
                this.Cursor = Cursors.Arrow;
                SpriteCanvas.Cursor = Cursors.Arrow;
            }
        }

        private bool HandleContentPivotPickMouseDown(MouseButtonEventArgs e, System.Windows.Point mousePos)
        {
            if (!_isAlignContentMode || !_isPickingContentPivot)
                return false;

            var clickedSprite = FindSpriteAtPosition(mousePos);
            if (clickedSprite == null || clickedSprite.Source is not BitmapSource bitmap)
            {
                ShowNotification("⚠️ Click on a sprite to set the pivot");
                e.Handled = true;
                return true;
            }

            var spriteBounds = GetElementBounds(clickedSprite);
            int pixelX = (int)Math.Floor(mousePos.X - spriteBounds.X);
            int pixelY = (int)Math.Floor(mousePos.Y - spriteBounds.Y);

            if (pixelX < 0 || pixelY < 0 || pixelX >= bitmap.PixelWidth || pixelY >= bitmap.PixelHeight)
            {
                ShowNotification("⚠️ Click inside the sprite canvas");
                e.Handled = true;
                return true;
            }

            using var imageSharp = ImageSharpConverter.FromBitmapSource(bitmap);
            if (imageSharp == null || !ContentAligner.TryGetOpaqueBounds(imageSharp, out var opaqueBounds))
            {
                ShowNotification("⚠️ Sprite has no opaque content for a pivot");
                e.Handled = true;
                return true;
            }

            if (!ContentAligner.TryGetNormalizedPivot(opaqueBounds, pixelX, pixelY, out double u, out double v))
            {
                ShowNotification("⚠️ Could not compute pivot");
                e.Handled = true;
                return true;
            }

            // Snap displayed pivot to the normalized reconstructable point (clamped into content)
            ContentAligner.GetPivotFromNormalized(opaqueBounds, u, v, out int snappedX, out int snappedY);

            _contentPivotSprite = clickedSprite;
            _contentPivotX = snappedX;
            _contentPivotY = snappedY;
            _contentPivotU = u;
            _contentPivotV = v;
            _hasContentPivot = true;

            // Ensure the pivot sprite is selected so Apply has a reference set
            if (!_selectedElements.Contains(clickedSprite))
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
                    ClearSelection();
                AddToSelection(clickedSprite);
            }

            UpdateContentPivotOverlay();
            _alignContentOptionsPanel?.SetPivotStatus($"Pivot ({snappedX},{snappedY})", true);

            _isPickingContentPivot = false;
            if (_alignContentOptionsPanel != null)
                _alignContentOptionsPanel.IsPickingPivot = false;
            this.Cursor = Cursors.Arrow;
            SpriteCanvas.Cursor = Cursors.Arrow;

            ShowNotification($"🎯 Pivot set at ({snappedX}, {snappedY}) — select frames & Apply");
            e.Handled = true;
            return true;
        }

        private void ClearContentPivot()
        {
            _hasContentPivot = false;
            _contentPivotSprite = null;
            _contentPivotX = 0;
            _contentPivotY = 0;
            _contentPivotU = 0;
            _contentPivotV = 0;
            RemoveContentPivotOverlay();
            _alignContentOptionsPanel?.SetPivotStatus("No pivot", false);
        }

        private void RemoveContentPivotOverlay()
        {
            if (_contentPivotOverlay != null)
            {
                SpriteCanvas.Children.Remove(_contentPivotOverlay);
                _contentPivotOverlay = null;
            }
        }

        private void UpdateContentPivotOverlay()
        {
            RemoveContentPivotOverlay();
            if (!_hasContentPivot || _contentPivotSprite == null)
                return;

            var bounds = GetElementBounds(_contentPivotSprite);
            const double arm = 6;
            var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x2B, 0xC2));
            brush.Freeze();
            var stroke = new SolidColorBrush(Colors.White);
            stroke.Freeze();

            _contentPivotOverlay = new Canvas
            {
                IsHitTestVisible = false,
                Width = 20,
                Height = 20
            };

            double cx = 10;
            double cy = 10;

            void AddLine(double x1, double y1, double x2, double y2, double thickness, Brush b)
            {
                var line = new Line
                {
                    X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                    Stroke = b,
                    StrokeThickness = thickness,
                    IsHitTestVisible = false
                };
                _contentPivotOverlay.Children.Add(line);
            }

            AddLine(cx - arm, cy, cx + arm, cy, 3, stroke);
            AddLine(cx, cy - arm, cx, cy + arm, 3, stroke);
            AddLine(cx - arm, cy, cx + arm, cy, 1.5, brush);
            AddLine(cx, cy - arm, cx, cy + arm, 1.5, brush);

            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 4,
                Height = 4,
                Fill = brush,
                Stroke = stroke,
                StrokeThickness = 1,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(dot, cx - 2);
            Canvas.SetTop(dot, cy - 2);
            _contentPivotOverlay.Children.Add(dot);

            Canvas.SetLeft(_contentPivotOverlay, bounds.X + _contentPivotX - 10);
            Canvas.SetTop(_contentPivotOverlay, bounds.Y + _contentPivotY - 10);
            Panel.SetZIndex(_contentPivotOverlay, 10000);
            SpriteCanvas.Children.Add(_contentPivotOverlay);
        }

        /// <summary>
        /// Shifts opaque pixels inside each selected sprite so content shares an anchor.
        /// Default: Right + Vertical Middle. With a manual pivot, snaps the content-relative landmark.
        /// Canvas size is unchanged.
        /// </summary>
        private void ApplyAlignContent()
        {
            var images = _selectedElements
                .OfType<System.Windows.Controls.Image>()
                .Where(IsInteractableSpriteImage)
                .ToList();

            // If a pivot sprite exists but isn't in the selection, include it as the reference
            if (_hasContentPivot && _contentPivotSprite != null &&
                IsInteractableSpriteImage(_contentPivotSprite) &&
                !images.Contains(_contentPivotSprite))
            {
                images.Insert(0, _contentPivotSprite);
            }

            if (images.Count == 0)
            {
                ShowNotification("⚠️ Select one or more frames, then Apply Align Content");
                return;
            }

            if (_hasContentPivot)
            {
                ApplyAlignContentByPivot(images);
                return;
            }

            var horizontal = _alignContentOptionsPanel?.Horizontal ?? ContentAlignHorizontal.Right;
            var vertical = _alignContentOptionsPanel?.Vertical ?? ContentAlignVertical.Middle;
            bool matchFirst = _alignContentOptionsPanel?.MatchFirst == true;

            int? referenceAnchorX = null;
            int? referenceAnchorY = null;

            if (matchFirst)
            {
                if (images[0].Source is not BitmapSource refBitmap)
                {
                    ShowNotification("⚠️ First selected sprite has no bitmap source");
                    return;
                }

                using var refImage = ImageSharpConverter.FromBitmapSource(refBitmap);
                if (refImage == null || !ContentAligner.TryGetOpaqueBounds(refImage, out var refBounds))
                {
                    ShowNotification("⚠️ First selected sprite has no opaque pixels to match");
                    return;
                }

                ContentAligner.GetContentAnchor(refBounds, horizontal, vertical, out int ax, out int ay);
                referenceAnchorX = ax;
                referenceAnchorY = ay;
            }

            var sprites = new List<System.Windows.Controls.Image>();
            var oldSources = new List<BitmapSource>();
            var newSources = new List<BitmapSource>();
            int skippedTransparent = 0;
            int skippedAligned = 0;
            int maxAbsDelta = 0;

            for (int i = 0; i < images.Count; i++)
            {
                // Match-first: leave the reference frame untouched
                if (matchFirst && i == 0)
                {
                    skippedAligned++;
                    continue;
                }

                var imageElement = images[i];
                if (imageElement.Source is not BitmapSource oldSource)
                {
                    skippedTransparent++;
                    continue;
                }

                using var imageSharp = ImageSharpConverter.FromBitmapSource(oldSource);
                if (imageSharp == null)
                {
                    skippedTransparent++;
                    continue;
                }

                if (!ContentAligner.TryGetOpaqueBounds(imageSharp, out var bounds))
                {
                    skippedTransparent++;
                    continue;
                }

                if (!ContentAligner.TryComputeDelta(
                        bounds,
                        imageSharp.Width,
                        imageSharp.Height,
                        horizontal,
                        vertical,
                        referenceAnchorX,
                        referenceAnchorY,
                        out int deltaX,
                        out int deltaY))
                {
                    skippedTransparent++;
                    continue;
                }

                if (deltaX == 0 && deltaY == 0)
                {
                    skippedAligned++;
                    continue;
                }

                maxAbsDelta = Math.Max(maxAbsDelta, Math.Max(Math.Abs(deltaX), Math.Abs(deltaY)));

                using var aligned = new Image<Rgba32>(imageSharp.Width, imageSharp.Height);
                aligned.Mutate(ctx =>
                    ctx.DrawImage(imageSharp, new SixLabors.ImageSharp.Point(deltaX, deltaY), 1f));

                var newSource = ImageSharpConverter.ToBitmapSource(aligned);
                sprites.Add(imageElement);
                oldSources.Add(oldSource is WriteableBitmap wb ? new WriteableBitmap(wb) : oldSource);
                newSources.Add(newSource);
            }

            if (sprites.Count == 0)
            {
                if (skippedAligned > 0 && skippedTransparent == 0)
                    ShowNotification("✅ Content already aligned");
                else if (skippedTransparent > 0)
                    ShowNotification("⚠️ No opaque content found to align");
                else
                    ShowNotification("⚠️ Nothing to align");
                return;
            }

            // Pixel masks are invalid after content shifts
            ClearPixelMaskSelectionOnly();

            var label = $"{DescribeContentAlign(horizontal, vertical)}" +
                        (matchFirst ? " (match first)" : "");
            var command = new FlipRotateCommand(sprites, oldSources, newSources, $"Align Content {label}", this);
            command.Execute();
            _undoRedoManager.AddCommand(command);

            string skipNote = skippedTransparent > 0 ? $", {skippedTransparent} empty skipped" : "";
            ShowNotification(
                $"✅ Aligned content in {sprites.Count} frame{(sprites.Count == 1 ? "" : "s")} " +
                $"→ {label} (max shift {maxAbsDelta}px){skipNote}");
            RefreshOnionSkin();
        }

        private void ApplyAlignContentByPivot(List<System.Windows.Controls.Image> images)
        {
            int targetX = _contentPivotX;
            int targetY = _contentPivotY;
            double u = _contentPivotU;
            double v = _contentPivotV;

            var sprites = new List<System.Windows.Controls.Image>();
            var oldSources = new List<BitmapSource>();
            var newSources = new List<BitmapSource>();
            int skippedTransparent = 0;
            int skippedAligned = 0;
            int maxAbsDelta = 0;

            foreach (var imageElement in images)
            {
                // Keep the pivot reference frame fixed
                if (imageElement == _contentPivotSprite)
                {
                    skippedAligned++;
                    continue;
                }

                if (imageElement.Source is not BitmapSource oldSource)
                {
                    skippedTransparent++;
                    continue;
                }

                using var imageSharp = ImageSharpConverter.FromBitmapSource(oldSource);
                if (imageSharp == null)
                {
                    skippedTransparent++;
                    continue;
                }

                if (!ContentAligner.TryGetOpaqueBounds(imageSharp, out var bounds))
                {
                    skippedTransparent++;
                    continue;
                }

                if (!ContentAligner.TryComputePivotDelta(bounds, u, v, targetX, targetY, out int deltaX, out int deltaY))
                {
                    skippedTransparent++;
                    continue;
                }

                if (deltaX == 0 && deltaY == 0)
                {
                    skippedAligned++;
                    continue;
                }

                maxAbsDelta = Math.Max(maxAbsDelta, Math.Max(Math.Abs(deltaX), Math.Abs(deltaY)));

                using var aligned = new Image<Rgba32>(imageSharp.Width, imageSharp.Height);
                aligned.Mutate(ctx =>
                    ctx.DrawImage(imageSharp, new SixLabors.ImageSharp.Point(deltaX, deltaY), 1f));

                var newSource = ImageSharpConverter.ToBitmapSource(aligned);
                sprites.Add(imageElement);
                oldSources.Add(oldSource is WriteableBitmap wb ? new WriteableBitmap(wb) : oldSource);
                newSources.Add(newSource);
            }

            if (sprites.Count == 0)
            {
                if (skippedAligned > 0 && skippedTransparent == 0)
                    ShowNotification("✅ Content already aligned to pivot");
                else if (images.Count == 1 && images[0] == _contentPivotSprite)
                    ShowNotification("⚠️ Select additional frames to align to the pivot");
                else if (skippedTransparent > 0)
                    ShowNotification("⚠️ No opaque content found to align");
                else
                    ShowNotification("⚠️ Nothing to align");
                return;
            }

            ClearPixelMaskSelectionOnly();

            var command = new FlipRotateCommand(
                sprites, oldSources, newSources,
                $"Align Content Pivot ({targetX},{targetY})", this);
            command.Execute();
            _undoRedoManager.AddCommand(command);

            // Pivot sprite was not moved — overlay stays valid
            UpdateContentPivotOverlay();

            string skipNote = skippedTransparent > 0 ? $", {skippedTransparent} empty skipped" : "";
            ShowNotification(
                $"✅ Aligned {sprites.Count} frame{(sprites.Count == 1 ? "" : "s")} to pivot ({targetX},{targetY}) " +
                $"(max shift {maxAbsDelta}px){skipNote}");
            RefreshOnionSkin();
        }

        private static string DescribeContentAlign(ContentAlignHorizontal h, ContentAlignVertical v)
        {
            string hs = h switch
            {
                ContentAlignHorizontal.Left => "Left",
                ContentAlignHorizontal.Center => "Center",
                _ => "Right"
            };
            string vs = v switch
            {
                ContentAlignVertical.Top => "Top",
                ContentAlignVertical.Bottom => "Bottom",
                _ => "Middle"
            };
            return $"{hs}+{vs}";
        }

        #endregion

        #region Layer Management

        private void BringToFrontTool_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElements.Count == 0)
            {
                ShowNotification("⚠️ Please select objects to bring to front");
                return;
            }

            // Get the highest Z-index in the canvas
            int maxZIndex = GetMaxZIndex();
            
            // Bring each selected element to front
            foreach (var element in _selectedElements)
            {
                Panel.SetZIndex(element, maxZIndex + 1);
            }
            
        }

        private void SendToBackTool_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElements.Count == 0)
            {
                ShowNotification("⚠️ Please select objects to send to back");
                return;
            }

            // Get the lowest Z-index in the canvas
            int minZIndex = GetMinZIndex();
            
            // Send each selected element to back
            foreach (var element in _selectedElements)
            {
                Panel.SetZIndex(element, minZIndex - 1);
            }
        }

        private int GetMaxZIndex()
        {
            int maxZIndex = 0;
            foreach (UIElement child in SpriteCanvas.Children)
            {
                int zIndex = Panel.GetZIndex(child);
                maxZIndex = Math.Max(maxZIndex, zIndex);
            }
            return maxZIndex;
        }

        private int GetMinZIndex()
        {
            int minZIndex = int.MaxValue;
            foreach (UIElement child in SpriteCanvas.Children)
            {
                int zIndex = Panel.GetZIndex(child);
                minZIndex = Math.Min(minZIndex, zIndex);
            }
            return minZIndex == int.MaxValue ? 0 : minZIndex;
        }


        #endregion

        #region Sprite List Management

        public void AddSpriteToList(System.Windows.Controls.Image sprite, string imagePath = null)
        {
            try
            {
                var spriteItem = new SpriteItem
                {
                    Image = sprite,
                    Source = (BitmapSource)sprite.Source,
                    Name = imagePath != null ? System.IO.Path.GetFileNameWithoutExtension(imagePath) : $"Sprite_{_spriteItems.Count + 1}",
                    X = Canvas.GetLeft(sprite),
                    Y = Canvas.GetTop(sprite),
                    Width = sprite.Width,
                    Height = sprite.Height,
                    IsVisible = true
                };

                // Update display properties
                UpdateSpriteItemProperties(spriteItem);
                ApplySpriteVisibility(spriteItem);

                // Add to ObservableCollection - UI will update automatically
                _spriteItems.Add(spriteItem);
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ Error adding sprite to list: {ex.Message}");
            }
        }

        public void RemoveSpriteFromList(System.Windows.Controls.Image sprite)
        {
            InvalidateCompositionSlot(sprite);
            InvalidateTimelineSprite(sprite);
            if (_onionManualPrev == sprite)
                _onionManualPrev = null;
            if (_onionManualNext == sprite)
                _onionManualNext = null;

            var itemToRemove = _spriteItems.FirstOrDefault(item => item.Image == sprite);
            if (itemToRemove != null)
            {
                // Remove from ObservableCollection - UI will update automatically
                _spriteItems.Remove(itemToRemove);
            }
        }

        private void UpdateSpriteItemProperties(SpriteItem spriteItem)
        {
            if (spriteItem?.Image == null) return;

            spriteItem.X = Canvas.GetLeft(spriteItem.Image);
            spriteItem.Y = Canvas.GetTop(spriteItem.Image);
            spriteItem.Width = spriteItem.Image.Width;
            spriteItem.Height = spriteItem.Image.Height;

            spriteItem.Dimensions = $"Size: {spriteItem.Width:F0} x {spriteItem.Height:F0}";
            spriteItem.Position = $"Position: ({spriteItem.X:F0}, {spriteItem.Y:F0})";
        }

        private void UpdateSpriteList()
        {
            if (SpriteListBox == null) return;

            // Update all sprite item properties
            // ObservableCollection will automatically notify UI of changes
            foreach (var item in _spriteItems)
            {
                UpdateSpriteItemProperties(item);
            }
        }

        public void UpdateSpriteListPositions()
        {
            // Update positions for all sprites (called when sprites are moved)
            foreach (var item in _spriteItems)
            {
                UpdateSpriteItemProperties(item);
            }
        }

        private void InitializeSpriteListEvents()
        {
            if (SpriteListBox != null)
            {
                // Bind ObservableCollection once - no need to rebind later
                SpriteListBox.ItemsSource = _spriteItems;
                SpriteListBox.SelectionChanged += SpriteListBox_SelectionChanged;
            }
        }

        private void ApplySpriteVisibility(SpriteItem item)
        {
            if (item?.Image == null)
                return;

            bool visible = item.IsVisible;
            item.Image.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            item.Image.IsHitTestVisible = visible;

            if (_freeFormOverlaysBySprite.TryGetValue(item.Image, out var overlay))
                overlay.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

            if (!visible)
            {
                if (_selectedElements.Contains(item.Image))
                    RemoveFromSelection(item.Image);

                if (_pixelSelectionMasks.Remove(item.Image))
                {
                    if (_freeFormOverlaysBySprite.TryGetValue(item.Image, out var maskOverlay))
                    {
                        SpriteCanvas.Children.Remove(maskOverlay);
                        _freeFormOverlaysBySprite.Remove(item.Image);
                    }
                }

                if (_selectedSpriteForMagicWand == item.Image)
                {
                    _selectedPixels.Clear();
                    UpdateSelectionSizeDisplay();
                }
            }
        }

        private void SpriteVisibilityToggle_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var element = sender as FrameworkElement;
            var item = element?.Tag as SpriteItem ?? element?.DataContext as SpriteItem;
            ToggleSpriteVisibility(item);
        }

        private void SpriteMoveUp_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var element = sender as FrameworkElement;
            var item = element?.Tag as SpriteItem ?? element?.DataContext as SpriteItem;
            MoveSpriteInList(item, -1);
        }

        private void SpriteMoveDown_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var element = sender as FrameworkElement;
            var item = element?.Tag as SpriteItem ?? element?.DataContext as SpriteItem;
            MoveSpriteInList(item, +1);
        }

        private void MoveSpriteUpFromList_Click(object sender, RoutedEventArgs e)
        {
            if (SpriteListBox?.SelectedItem is SpriteItem item)
                MoveSpriteInList(item, -1);
        }

        private void MoveSpriteDownFromList_Click(object sender, RoutedEventArgs e)
        {
            if (SpriteListBox?.SelectedItem is SpriteItem item)
                MoveSpriteInList(item, +1);
        }

        /// <summary>
        /// Reorders the right-hand sprite list and syncs canvas Z-order to match (top of list = back).
        /// </summary>
        private void MoveSpriteInList(SpriteItem item, int delta)
        {
            if (item == null || _spriteItems == null)
                return;

            int index = _spriteItems.IndexOf(item);
            if (index < 0)
                return;

            int newIndex = index + delta;
            if (newIndex < 0 || newIndex >= _spriteItems.Count)
                return;

            _spriteItems.Move(index, newIndex);
            SyncCanvasZOrderFromList();

            if (SpriteListBox != null)
            {
                SpriteListBox.SelectedItem = item;
                SpriteListBox.ScrollIntoView(item);
            }
        }

        private void SyncCanvasZOrderFromList()
        {
            for (int i = 0; i < _spriteItems.Count; i++)
            {
                var image = _spriteItems[i]?.Image;
                if (image != null)
                    Panel.SetZIndex(image, i);
            }
        }

        private void ToggleSpriteVisibilityFromList_Click(object sender, RoutedEventArgs e)
        {
            if (SpriteListBox?.SelectedItem is SpriteItem item)
                ToggleSpriteVisibility(item);
        }

        private void ToggleSpriteVisibility(SpriteItem item)
        {
            if (item == null)
                return;

            item.IsVisible = !item.IsVisible;
            ApplySpriteVisibility(item);
        }

        private void SpriteListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Prevent recursive updates
            if (_updatingSpriteListSelection) return;

            try
            {
                _updatingSpriteListSelection = true;

                // Clear current canvas selections
                ClearAllSelections();

                // Add selected sprite items to canvas selection
                foreach (SpriteItem selectedItem in SpriteListBox.SelectedItems)
                {
                    if (selectedItem?.Image != null)
                    {
                        AddToSelection(selectedItem.Image);
                    }
                }
                
                // Update sprite info box
                UpdateSpriteInfoBox();
            }
            finally
            {
                _updatingSpriteListSelection = false;
            }
        }

        private void UpdateSpriteListSelection()
        {
            if (SpriteListBox == null || _updatingSpriteListSelection) return;

            try
            {
                _updatingSpriteListSelection = true;

                // Clear current list selection
                SpriteListBox.SelectedItems.Clear();

                // Select items in list that correspond to selected canvas elements
                foreach (var element in _selectedElements)
                {
                    if (element is System.Windows.Controls.Image image)
                    {
                        var spriteItem = _spriteItems.FirstOrDefault(item => item.Image == image);
                        if (spriteItem != null)
                        {
                            SpriteListBox.SelectedItems.Add(spriteItem);
                        }
                    }
                }

                // Scroll the first selected item into view
                if (SpriteListBox.SelectedItems.Count > 0)
                {
                    SpriteListBox.ScrollIntoView(SpriteListBox.SelectedItems[0]);
                }
            }
            finally
            {
                _updatingSpriteListSelection = false;
            }
        }

        private void SpriteListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (SpriteListBox.SelectedItem is SpriteItem selectedItem && selectedItem.Image != null)
            {
                FocusOnSprite(selectedItem.Image);
            }
        }

        private void FocusOnSprite_Click(object sender, RoutedEventArgs e)
        {
            if (SpriteListBox.SelectedItem is SpriteItem selectedItem && selectedItem.Image != null)
            {
                FocusOnSprite(selectedItem.Image);
            }
        }

        private void DeleteSpriteFromList_Click(object sender, RoutedEventArgs e)
        {
            if (SpriteListBox.SelectedItem is SpriteItem selectedItem && selectedItem.Image != null)
            {
                // Select the sprite on canvas first
                ClearAllSelections();
                AddToSelection(selectedItem.Image);
                
                // Then delete it using the existing delete functionality
                DeleteTool_Click(sender, e);
            }
        }

        private void ExportSpriteFromList_Click(object sender, RoutedEventArgs e)
        {
            if (SpriteListBox.SelectedItem is SpriteItem selectedItem && selectedItem.Image != null)
            {
                // Select the sprite on canvas first
                ClearAllSelections();
                AddToSelection(selectedItem.Image);
                
                // Then export it using the existing export functionality
                ExportTool_Click(sender, e);
            }
        }

        private void FocusOnSprite(System.Windows.Controls.Image sprite)
        {
            if (sprite == null) return;

            try
            {
                // Calculate sprite position
                double spriteX = Canvas.GetLeft(sprite);
                double spriteY = Canvas.GetTop(sprite);
                double spriteWidth = sprite.Width;
                double spriteHeight = sprite.Height;

                if (double.IsNaN(spriteX)) spriteX = 0;
                if (double.IsNaN(spriteY)) spriteY = 0;

                // Calculate center position
                double centerX = spriteX + spriteWidth / 2;
                double centerY = spriteY + spriteHeight / 2;

                // Apply zoom factor to the center position
                double zoomedCenterX = centerX * _zoomFactor;
                double zoomedCenterY = centerY * _zoomFactor;

                // Calculate scroll position to center the sprite in the viewport
                // The viewport size is already in screen coordinates, so we need to account for zoom
                double scrollX = Math.Max(0, zoomedCenterX - CanvasScrollViewer.ViewportWidth / 2);
                double scrollY = Math.Max(0, zoomedCenterY - CanvasScrollViewer.ViewportHeight / 2);

                // Apply scroll position
                CanvasScrollViewer.ScrollToHorizontalOffset(scrollX);
                CanvasScrollViewer.ScrollToVerticalOffset(scrollY);

                // Select the sprite
                ClearAllSelections();
                AddToSelection(sprite);
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ Error focusing on sprite: {ex.Message}");
            }
        }

        #endregion

        #region Brush Tool


        private void UpdateSpriteItemSource(System.Windows.Controls.Image targetImage, BitmapSource newSource)
        {
            var spriteItem = _spriteItems.FirstOrDefault(item => item.Image == targetImage);
            if (spriteItem != null)
                spriteItem.Source = newSource;
        }

        private void UpdateSpriteItemFromCanvas(System.Windows.Controls.Image targetImage)
        {
                var spriteItem = _spriteItems.FirstOrDefault(item => item.Image == targetImage);
                if (spriteItem != null)
                {
                spriteItem.Source = (BitmapSource)targetImage.Source;
                spriteItem.Width = targetImage.Width;
                spriteItem.Height = targetImage.Height;
                spriteItem.X = Canvas.GetLeft(targetImage);
                spriteItem.Y = Canvas.GetTop(targetImage);
                spriteItem.Dimensions = $"Size: {spriteItem.Width:F0} x {spriteItem.Height:F0}";
                spriteItem.Position = $"Position: ({spriteItem.X:F0}, {spriteItem.Y:F0})";
            }
        }

        // Public wrappers for StandardizeSpriteCommand
        public void UpdateSpriteItemFromCanvasPublic(System.Windows.Controls.Image targetImage) => UpdateSpriteItemFromCanvas(targetImage);
        public void UpdateSelectionBorderPublic(UIElement element) => UpdateSelectionBorder(element);
        public void UpdateSelectedSpriteInfoPublic(SpriteItem spriteItem) => UpdateSelectedSpriteInfo(spriteItem);
        public List<UIElement> GetSelectedElements() => _selectedElements;

        #endregion

        #region Info Dialog

        private void InfoTool_Click(object sender, RoutedEventArgs e)
        {
            // Deselect all tools before showing info dialog
            DeselectAllTools();
            ShowInfoDialog();
        }

        private void ShowInfoDialog()
        {
            var infoWindow = new Window
            {
                Title = "Sprite Canvas Editor - Help & Shortcuts",
                Width = 740,
                Height = 680,
                Owner = Window.GetWindow(this),
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = System.Windows.ResizeMode.CanResize,
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 248, 248))
            };

            var scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(10)
            };

            var stackPanel = new StackPanel
            {
                Margin = new Thickness(10)
            };

            // Title
            var titleText = new TextBlock
            {
                Text = "Sprite Canvas Editor - Help & Shortcuts",
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 25),
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 100, 200))
            };
            stackPanel.Children.Add(titleText);

            // Tools Section
            AddSection(stackPanel, "🛠️ Selection & Editing Tools", new[]
            {
                "Select Area - Click and drag to select whole sprites",
                "  Sprite handles - Drag blue corner/edge handles on a selected sprite to resize its pixel canvas",
                "Magic Wand - Click a sprite to select similar pixels",
                "  Tolerance, Contiguous, and Match alpha are in the tool options bar",
                "  All opaque selects every non-transparent pixel on the selected sprites",
                "  Shift adds to the selection, Alt subtracts, Esc clears it",
                "  Ctrl+Arrow or Ctrl+Drag moves the selected pixels",
                "Pixel Rectangle Select - Drag on a sprite to select a pixel box",
                "  Uses the same Shift / Alt / Esc / Ctrl+Arrow / Ctrl+Drag rules as Magic Wand",
                "Mirror/Slice - Create an axis locked to sprite bounds",
                "  Drag red vertices along the blue bounding box edges",
                "  Orange dashed line is the axis; green arrow flips the mirror side",
                "  Slice cuts the sprite along the axis into two pieces",
                "  Mirror creates a new sprite with one side mirrored",
                "  Hold Shift while dragging to snap the axis to nearest 5°",
                "Layer via Cut - Selection to a new layer and punch a hole (scissors button)",
                "Layer via Copy - Shift+scissors keeps the original intact",
                "Ctrl+C / Ctrl+X - Copy or cut the pixel selection when one is active, otherwise the selected sprites",
                "Ctrl+V - Paste clipboard as new sprite layer(s)",
                "Grid Slice - Slice images into grid cells",
                "Detect Islands - Split an irregular spritesheet by opaque regions",
                "  Detect scans the selection; Extract creates new sprites from checked islands",
                "  Min px, Merge gap, Pad, and Remove sheet are in the tool options bar",
                "Merge - Combine images within the grid area",
                "Eyedropper - Click a pixel to sample its color for the brush",
                "Brush Tool - Paint the selected brush color onto pixels",
                "  A transparent brush color works as an eraser",
                "Delete - Clear selected pixels when a pixel mask is active, otherwise delete selected sprites",
                "Export - Export selected images as PNG/BMP"
            });

            // Alignment Tools Section
            AddSection(stackPanel, "📐 Alignment Tools", new[]
            {
                "Align Center - Align objects to center horizontally",
                "Align Middle - Align objects to middle vertically",
                "Distribute Horizontal - Space objects evenly horizontally",
                "Distribute Vertical - Space objects evenly vertically",
                "Align Content - Shift opaque pixels inside frames (keeps canvas size)",
                "  Default: Right + Vertical Middle",
                "  Options: Left/Center/Right × Top/Middle/Bottom",
                "  Match first: pin the first selected frame, snap others to its content anchor",
                "  Pick Pivot: click a landmark; other frames snap that relative point",
                "  A manual pivot overrides H/V when set",
                "  One undo for the whole batch",
                "Onion Skin - Ghost prev/next frames stacked on the focused sprite",
                "  Pick Prev / Pick Next: click sprites to assign ghosts manually",
                "  Clear picks: fall back to auto neighbors (selection strip / list order)",
                "  Cyan = previous, orange = next (when Tint is on)",
                "Composition Preview - Pick slots A/B and see a live blended preview",
                "  Live keeps a slot following the focused sprite",
                "  Layout: Overlap or Side by side; Blend: Normal, Additive, Difference",
                "Animation Timeline - Filmstrip play/scrub with live preview",
                "  Add Selected or Pick to build the strip; check frames to include in playback"
            });

            // Layer Management Section
            AddSection(stackPanel, "📚 Layer Management", new[]
            {
                "Bring to Front - Move selected objects to top layer",
                "Send to Back - Move selected objects to bottom layer"
            });

            // Transform Tools Section
            AddSection(stackPanel, "🔄 Transform Tools", new[]
            {
                "Flip Horizontal - Mirror objects horizontally",
                "Flip Vertical - Mirror objects vertically",
                "Rotate 90° Clockwise - Rotate objects 90° clockwise",
                "Rotate 90° Counter-Clockwise - Rotate objects 90° counter-clockwise",
                "Rotate 45° / 45° CCW - Pixel-art rotate via Rotsprite",
                "Rotate by Angle - Enter any degrees (Rotsprite; +CW / −CCW)",
                "Standardize - Resize sprites to standard dimensions (Auto, Custom, or Trim)",
                "Color Adjust - Hue, saturation, lightness, contrast, RGB tint, and opacity",
                "  Select one or more sprites, preview with the sliders, then Apply or Reset"
            });

            // Advanced Selection Tools Section
            AddSection(stackPanel, "🎯 Advanced Selection Tools", new[]
            {
                "Magic Wand / Pixel Rectangle - Select and move pixels within sprites",
                "  Shows the exact shape of selected pixels",
                "  Works across every selected sprite",
                "  Works with Layer via Cut/Copy and Ctrl+C / Ctrl+X",
                "  Undo/Redo support for pixel movements and clears",
                "",
                "Eyedropper - Sample colors from sprites for brush painting",
                "  Click any pixel to sample its exact color",
                "  Updates the Brush Color Picker",
                "  Shows RGB values in the notification",
                "  Exits after sampling"
            });

            // Keyboard Shortcuts Section
            AddSection(stackPanel, "⌨️ Keyboard Shortcuts", new[]
            {
                "F1 - Open this help",
                "Ctrl + Mouse Wheel - Zoom in/out",
                "Shift (while dragging a Mirror/Slice vertex) - Snap axis angle to nearest 5°",
                "Shift + Magic Wand / Pixel Rect / All opaque - Add to the pixel selection",
                "Alt + Magic Wand / Pixel Rect / All opaque - Subtract from the pixel selection",
                "Shift + scissors - Layer via Copy",
                "Esc - Clear the pixel selection",
                "Ctrl + Arrow Keys - Move selected pixels 1px, or sprites if no pixel selection",
                "Ctrl + Drag - Move selected pixels (Magic Wand / Pixel Rect)",
                "Ctrl + A - Select all sprites",
                "Ctrl + C - Copy pixel selection, or selected sprites",
                "Ctrl + X - Cut pixel selection, or selected sprites",
                "Ctrl + V - Paste sprites",
                "Ctrl + Z - Undo last action",
                "Ctrl + Y / Ctrl + Shift + Z - Redo last action",
                "Ctrl + G - Reset grid guides",
                "Delete - Clear selected pixels, or delete selected sprites",
                "Double-click sprite in list - Focus on sprite"
            });

            // Mouse Operations Section
            AddSection(stackPanel, "🖱️ Mouse Operations", new[]
            {
                "Click + Drag - Move objects",
                "Drag selection handles - Resize selected sprite pixel canvas",
                "Ctrl + Click - Multi-select objects",
                "Shift / Ctrl + Click in the sprite list - Extend the list selection",
                "Ctrl + Drag - Move selected pixels within sprite (Magic Wand / Pixel Rect)",
                "Right-click sprite in list - Context menu",
                "Drag and drop files - Add images to canvas (APNG auto-extracts frames)",
                "Mouse wheel - Scroll canvas (when not holding Ctrl)",
                "Middle-click + Drag - Pan canvas"
            });

            // Grid System Section
            AddSection(stackPanel, "🔲 Grid System", new[]
            {
                "Grid Width/Height - Set grid cell dimensions",
                "Offset X/Y - Adjust grid starting position",
                "Show Grid - Toggle grid visibility",
                "Snap to Grid - Objects snap to grid intersections",
                "Blue guides - Visual grid boundaries",
                "Drag guides - Adjust grid offset and size"
            });

            // Sprite List Section
            AddSection(stackPanel, "📋 Sprite List Panel", new[]
            {
                "Shows thumbnails of all canvas images",
                "Displays dimensions and position for each sprite",
                "Click to select sprites on canvas",
                "Real-time position updates",
                "Context menu for sprite actions",
                "Position editing - Change X/Y coordinates directly"
            });

            // Background Options Section
            AddSection(stackPanel, "🎨 Background Options", new[]
            {
                "Checkerboard - Transparent background pattern",
                "Solid Dark - Dark solid background",
                "Solid Light - Light solid background",
                "Grid Only - Show only grid lines",
                "Transparent - Completely transparent background"
            });

            // Status Bar Section
            AddSection(stackPanel, "📊 Status Information", new[]
            {
                "Coordinates - Current mouse position",
                "Zoom Level - Current zoom percentage",
                "Grid Info - Grid size and snap status",
                "Real-time updates as you work"
            });

            // Workflow Tips Section
            AddSection(stackPanel, "💡 Workflow Tips", new[]
            {
                "Magic Wand + Layer via Cut - Extract sprites as new layers",
                "  Use Magic Wand, Pixel Rect, or All opaque to select pixels",
                "  Layer via Cut (scissors) or Ctrl+X moves them to a new layer / clipboard",
                "  Shift+scissors or Ctrl+C duplicates without punching the original",
                "",
                "Eyedropper + Brush - Match colors perfectly",
                "  Sample colors from existing sprites",
                "  Paint with exact matching colors",
                "  Use a transparent brush color to erase pixels",
                "",
                "Standardize Tool - Clean up sprite dimensions",
                "  Auto mode: Rounds to nearest multiple of 32",
                "  Custom mode: Set exact dimensions",
                "  Trim mode: Crop transparent edges to opaque bounds",
                "",
                "Detect Islands - Split a packed sheet",
                "  Select the sheet, Detect, uncheck noise, then Extract",
                "  Raise Merge when particles that belong to one frame sit apart"
            });

            scrollViewer.Content = stackPanel;
            infoWindow.Content = scrollViewer;

            infoWindow.ShowDialog();
        }

        private void AddSection(StackPanel parent, string title, string[] items)
        {
            // Section title
            var titleText = new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 15, 0, 8),
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 100, 200))
            };
            parent.Children.Add(titleText);

            // Section items. Lines that start with two spaces are nested notes.
            foreach (var item in items)
            {
                if (string.IsNullOrEmpty(item))
                {
                    parent.Children.Add(new TextBlock { Height = 6 });
                    continue;
                }

                bool nested = item.StartsWith("  ", StringComparison.Ordinal);
                string text = nested ? item.TrimStart() : item;
                if (text.StartsWith("• ", StringComparison.Ordinal))
                    text = text[2..];

                parent.Children.Add(new TextBlock
                {
                    Text = nested ? text : $"• {text}",
                    FontSize = 12,
                    Margin = nested ? new Thickness(32, 1, 0, 1) : new Thickness(15, 2, 0, 2),
                    Foreground = nested
                        ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(70, 70, 70))
                        : System.Windows.Media.Brushes.Black,
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        #endregion

        #region Sprite Position Editing

        private void SpritePositionTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Apply position changes automatically
            ApplyPositionChanges();
        }

        private void ApplyPositionChanges()
        {
            if (SpriteListBox.SelectedItem is SpriteItem selectedSprite)
            {
                try
                {
                    // Parse the new position values
                    if (double.TryParse(SpriteXTextBox.Text, out double newX) && 
                        double.TryParse(SpriteYTextBox.Text, out double newY))
                    {
                        // Find the corresponding image in the canvas
                        var imageElement = FindImageElementBySpriteItem(selectedSprite);
                        if (imageElement != null)
                        {
                            // Apply the new position
                            Canvas.SetLeft(imageElement, newX);
                            Canvas.SetTop(imageElement, newY);
                            
                            // Update the sprite item properties
                            UpdateSpriteItemFromCanvas(imageElement);
                            
                            // Update selection border if this sprite is selected
                            if (_selectedElements.Contains(imageElement))
                            {
                                UpdateSelectionBorder(imageElement);
                            }
                            
                            // Update sprite info display
                            UpdateSelectedSpriteInfo(selectedSprite);
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Silently handle errors to avoid interrupting user input
                    MainWindow.Log($"Error updating sprite position: {ex.Message}");
                }
            }
        }

        private System.Windows.Controls.Image FindImageElementBySpriteItem(SpriteItem spriteItem)
        {
            // Return the image directly from the sprite item if available
            if (spriteItem?.Image != null)
            {
                return spriteItem.Image;
            }
            
            // Fallback: Find the image element in the canvas that corresponds to this sprite item
            // This is less reliable but kept as backup
            foreach (UIElement child in SpriteCanvas.Children)
            {
                if (child is System.Windows.Controls.Image image && child != _selectionRectangle)
                {
                    // Check if this image matches the sprite item
                    if (image.Source == spriteItem.Source)
                    {
                        return image;
                    }
                }
            }
            return null;
        }

        private void UpdateSelectedSpriteInfo(SpriteItem spriteItem)
        {
            if (spriteItem != null)
            {
                var imageElement = FindImageElementBySpriteItem(spriteItem);
                if (imageElement != null)
                {
                    double left = Canvas.GetLeft(imageElement);
                    double top = Canvas.GetTop(imageElement);
                    double width = imageElement.ActualWidth > 0 ? imageElement.ActualWidth : 32;
                    double height = imageElement.ActualHeight > 0 ? imageElement.ActualHeight : 32;
                    
                    SelectedSpriteInfo.Text = $"Selected: {spriteItem.Name}\n" +
                                            $"Size: {width:F0} x {height:F0}\n" +
                                            $"Position: ({left:F0}, {top:F0})";
                }
            }
            else
            {
                SelectedSpriteInfo.Text = "No sprite selected";
            }
        }

        private void UpdateSpriteInfoBox()
        {
            if (SpriteListBox.SelectedItem is SpriteItem selectedSprite)
            {
                // Update the position text boxes with current sprite position
                var imageElement = FindImageElementBySpriteItem(selectedSprite);
                if (imageElement != null)
                {
                    double left = Canvas.GetLeft(imageElement);
                    double top = Canvas.GetTop(imageElement);
                    
                    // Update text boxes without triggering text changed event
                    SpriteXTextBox.TextChanged -= SpritePositionTextBox_TextChanged;
                    SpriteYTextBox.TextChanged -= SpritePositionTextBox_TextChanged;
                    
                    SpriteXTextBox.Text = left.ToString("F0");
                    SpriteYTextBox.Text = top.ToString("F0");
                    
                    SpriteXTextBox.TextChanged += SpritePositionTextBox_TextChanged;
                    SpriteYTextBox.TextChanged += SpritePositionTextBox_TextChanged;

                    // Enable SpriteInfoBox
                    SpriteInfoBox.IsEnabled = true;
                    
                    // Update sprite info display
                    UpdateSelectedSpriteInfo(selectedSprite);
                }
            }
            else
            {
                // Clear the text boxes and info when nothing is selected
                SpriteXTextBox.TextChanged -= SpritePositionTextBox_TextChanged;
                SpriteYTextBox.TextChanged -= SpritePositionTextBox_TextChanged;
                
                SpriteXTextBox.Text = "";
                SpriteYTextBox.Text = "";
                
                SpriteXTextBox.TextChanged += SpritePositionTextBox_TextChanged;
                SpriteYTextBox.TextChanged += SpritePositionTextBox_TextChanged;

                // Disable SpriteInfoBox
                SpriteInfoBox.IsEnabled = false;
                
                SelectedSpriteInfo.Text = "No sprite selected";
            }
        }

        public void UpdateSpriteInfoBoxFromCanvas()
        {
            // Update sprite info box when canvas selection changes
            if (_selectedElements.Count == 1 && _selectedElements[0] is System.Windows.Controls.Image selectedImage)
            {
                // Find the corresponding sprite item
                var spriteItem = FindSpriteItemByImage(selectedImage);
                if (spriteItem != null)
                {
                    // Update the sprite list selection to match canvas selection
                    SpriteListBox.SelectedItem = spriteItem;
                    
                    // Update the info box
                    UpdateSpriteInfoBox();
                }
            }
            else if (_selectedElements.Count == 0)
            {
                // Don't clear the list selection, just update the info box
                // This allows the user to keep their list selection while having no canvas selection
                UpdateSpriteInfoBox();
            }
        }

        private SpriteItem FindSpriteItemByImage(System.Windows.Controls.Image image)
        {
            // Find the sprite item that corresponds to this image
            foreach (SpriteItem spriteItem in SpriteListBox.Items)
            {
                if (spriteItem.Image == image)
                {
                    return spriteItem;
                }
            }
            return null;
        }

        private void StandardizeTool_Click(object sender, RoutedEventArgs e)
        {
            // Deselect all tools before opening standardize dialog
            DeselectAllTools();
            
            if (SpriteListBox.SelectedItems.Count > 0)
            {
                // Get the first selected sprite for dialog display purposes
                var firstSelectedSprite = SpriteListBox.SelectedItems[0] as SpriteItem;
                
                if (firstSelectedSprite != null)
                {
                    // Find the corresponding image in the canvas
                    var imageElement = FindImageElementBySpriteItem(firstSelectedSprite);
                    if (imageElement != null && imageElement.Source is BitmapSource source)
                    {
                        // Ensure we have a proper BitmapSource for processing
                        BitmapSource oldSource = source;
                        
                        // If it's a WriteableBitmap, create a copy to avoid potential issues
                        if (source is WriteableBitmap writeableBitmap)
                        {
                            // Create a new WriteableBitmap from the existing one
                            oldSource = new WriteableBitmap(writeableBitmap);
                        }
                        
                        // Store current sprite info for dialog
                        _currentSpriteForStandardize = firstSelectedSprite;
                        _currentImageElementForStandardize = imageElement;
                        _currentBitmapSourceForStandardize = oldSource;
                        
                        // Update dialog text with current size and selection count (with null check)
                        if (StandardizeCurrentSizeText != null)
                        {
                            if (SpriteListBox.SelectedItems.Count == 1)
                            {
                                StandardizeCurrentSizeText.Text = $"Current size: {firstSelectedSprite.Width:F0} x {firstSelectedSprite.Height:F0} pixels";
                            }
                            else
                            {
                                StandardizeCurrentSizeText.Text = $"Selected {SpriteListBox.SelectedItems.Count} sprites (Auto will fit the largest)";
                            }
                        }
                        
                        int suggestedWidth;
                        int suggestedHeight;
                        if (!TryGetAutoStandardizeSizeForSelection(out suggestedWidth, out suggestedHeight))
                        {
                            int stdBlock = Sprite.DefaultSize;
                            suggestedWidth = ((int)firstSelectedSprite.Width + stdBlock - 1) / stdBlock * stdBlock;
                            suggestedHeight = ((int)firstSelectedSprite.Height + stdBlock - 1) / stdBlock * stdBlock;
                            suggestedWidth = Math.Max(stdBlock, suggestedWidth);
                            suggestedHeight = Math.Max(stdBlock, suggestedHeight);
                        }
                        
                        if (StandardizeWidthTextBox != null && StandardizeHeightTextBox != null)
                        {
                            StandardizeWidthTextBox.Text = suggestedWidth.ToString();
                            StandardizeHeightTextBox.Text = suggestedHeight.ToString();
                        }
                        
                        // Reset radio buttons (with null checks)
                        if (StandardizeAutoRadio != null && StandardizeCustomRadio != null && CustomSizePanel != null)
                        {
                            StandardizeAutoRadio.IsChecked = true;
                            StandardizeCustomRadio.IsChecked = false;
                            if (StandardizeTrimRadio != null)
                                StandardizeTrimRadio.IsChecked = false;
                            CustomSizePanel.IsEnabled = false;
                        }
                        
                        // Show standardize dialog
                        StandardizeDialogHost.IsOpen = true;
                    }
                }
            }
            else
            {
                // No sprite selected - show notification
                ShowNotification("⚠️ Please select one or more sprites to standardize");
            }
        }

        /// <summary>
        /// Auto size = max pixel width/height across the current list selection,
        /// each dimension rounded up to the project sprite-size block (e.g. 32).
        /// </summary>
        private bool TryGetAutoStandardizeSizeForSelection(out int targetWidth, out int targetHeight)
        {
            targetWidth = 0;
            targetHeight = 0;
            if (SpriteListBox?.SelectedItems == null || SpriteListBox.SelectedItems.Count == 0)
                return false;

            int maxW = 0;
            int maxH = 0;
            bool any = false;

            foreach (SpriteItem selectedSprite in SpriteListBox.SelectedItems)
            {
                var imageElement = FindImageElementBySpriteItem(selectedSprite);
                if (imageElement?.Source is not BitmapSource source)
                    continue;

                maxW = Math.Max(maxW, source.PixelWidth);
                maxH = Math.Max(maxH, source.PixelHeight);
                any = true;
            }

            if (!any || maxW <= 0 || maxH <= 0)
                return false;

            int stdBlock = Sprite.DefaultSize;
            if (stdBlock < 1)
                stdBlock = Sprite.DefaultSize;

            targetWidth = ((maxW + stdBlock - 1) / stdBlock) * stdBlock;
            targetHeight = ((maxH + stdBlock - 1) / stdBlock) * stdBlock;
            targetWidth = Math.Max(stdBlock, targetWidth);
            targetHeight = Math.Max(stdBlock, targetHeight);
            return true;
        }

        private void StandardizeSprite(System.Windows.Controls.Image imageElement, BitmapSource oldSource, int targetWidth, int targetHeight)
        {
            // Convert to ImageSharp
            using var imageSharp = ImageSharpConverter.FromBitmapSource(oldSource);
            if (imageSharp != null)
            {
                // Create standardized image
                using var standardizedImage = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(targetWidth, targetHeight);
                
                // Fill with transparent background
                standardizedImage.ProcessPixelRows(accessor =>
                {
                    for (int y = 0; y < accessor.Height; y++)
                    {
                        var row = accessor.GetRowSpan(y);
                        for (int x = 0; x < row.Length; x++)
                        {
                            row[x] = new SixLabors.ImageSharp.PixelFormats.Rgba32(0, 0, 0, 0);
                        }
                    }
                });
                
                // Center the original image
                int centerX = (targetWidth - imageSharp.Width) / 2;
                int centerY = (targetHeight - imageSharp.Height) / 2;
                standardizedImage.Mutate(ctx => ctx.DrawImage(imageSharp, new SixLabors.ImageSharp.Point(centerX, centerY), 1f));
                
                // Convert to BitmapSource
                var newSource = ImageSharpConverter.ToBitmapSource(standardizedImage);
                
                // Create and execute undo command
                var command = new StandardizeSpriteCommand(
                    imageElement,
                    oldSource,
                    newSource,
                    imageElement.Width,
                    imageElement.Height,
                    targetWidth,
                    targetHeight,
                    this);
                
                command.Execute();
                _undoRedoManager.AddCommand(command);
                
                ShowNotification($"✅ Sprite standardized to {targetWidth}x{targetHeight}");
            }
        }

        /// <summary>
        /// Crops transparent padding from a sprite down to the opaque pixel bounds.
        /// Returns false if the sprite is fully transparent (left unchanged).
        /// </summary>
        private bool TrimSprite(System.Windows.Controls.Image imageElement, BitmapSource oldSource)
        {
            using var imageSharp = ImageSharpConverter.FromBitmapSource(oldSource);
            if (imageSharp == null)
                return false;

            if (!TryGetOpaqueBounds(imageSharp, out var bounds))
                return false;

            // Already tight — nothing to do
            if (bounds.X == 0 && bounds.Y == 0 &&
                bounds.Width == imageSharp.Width && bounds.Height == imageSharp.Height)
                return false;

            using var trimmed = imageSharp.Clone(ctx => ctx.Crop(bounds));
            var newSource = ImageSharpConverter.ToBitmapSource(trimmed);

            var command = new StandardizeSpriteCommand(
                imageElement,
                oldSource,
                newSource,
                imageElement.Width,
                imageElement.Height,
                trimmed.Width,
                trimmed.Height,
                this);

            command.Execute();
            _undoRedoManager.AddCommand(command);
            return true;
        }

        private static bool TryGetOpaqueBounds(SixLabors.ImageSharp.Image<Rgba32> image, out SixLabors.ImageSharp.Rectangle bounds)
        {
            int minX = image.Width;
            int minY = image.Height;
            int maxX = -1;
            int maxY = -1;

            image.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    for (int x = 0; x < row.Length; x++)
                    {
                        if (row[x].A == 0)
                            continue;

                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            });

            if (maxX < minX || maxY < minY)
            {
                bounds = default;
                return false;
            }

            bounds = new SixLabors.ImageSharp.Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
            return true;
        }

        #endregion

        #region Drag and Drop Events

        private void SpriteListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var listBox = (ListBox)sender;
            var item = FindAncestor<ListBoxItem>((DependencyObject)e.OriginalSource);

            if (item?.DataContext is SpriteItem spriteItem)
            {
                bool isCtrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                bool isShift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

                if (!item.IsSelected && !isCtrl && !isShift)
                {
                    listBox.SelectedItems.Clear();
                    listBox.SelectedItem = spriteItem;
                }

                var selectedSprites = listBox.SelectedItems.Cast<SpriteItem>().ToList();
                if (!selectedSprites.Contains(spriteItem))
                {
                    selectedSprites.Add(spriteItem);
                }

                _draggedSpriteItem = spriteItem;
                _draggedSpriteItems = selectedSprites;
                _dragStartPoint = e.GetPosition(listBox);
            }
            else
            {
                ResetDragState();
            }
        }

        private void SpriteListBox_MouseMove(object sender, MouseEventArgs e)
        {
            if (_draggedSpriteItems == null || _draggedSpriteItems.Count == 0 || e.LeftButton != MouseButtonState.Pressed)
                return;

            var currentPosition = e.GetPosition(SpriteListBox);
            var diff = currentPosition - _dragStartPoint;

            if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
            {
                StartDragOperation();
            }
        }

        private void SpriteListBox_MouseLeave(object sender, MouseEventArgs e)
        {
            // Only reset if no drag is active
            if (_draggedSpriteItem != null)
                ResetDragState();
        }

        private void StartDragOperation()
        {
            var validItems = _draggedSpriteItems
                .Where(item => item?.Image?.Source != null)
                .ToList();

            if (validItems.Count == 0)
            {
                ResetDragState();
                return;
            }

            var dragData = new DataObject();
            if (validItems.Count == 1)
            {
                var singleItem = validItems[0];
                dragData.SetData("SpriteItem", singleItem);
                dragData.SetData("SpriteImage", singleItem.Image.Source);
                dragData.SetData("SpriteSize", new System.Windows.Size(singleItem.Width, singleItem.Height));
                if (singleItem.Image.Source is BitmapSource source)
                {
                    dragData.SetData(SpriteStudioDragDrop.DataFormat, new SpriteDragData
                    {
                        SourceKind = SpriteSourceKind.CanvasTemporary,
                        Image = source,
                        DisplayName = singleItem.Name,
                    });
                }
            }
            dragData.SetData("SpriteItems", validItems);

            DragDrop.DoDragDrop(SpriteListBox, dragData, DragDropEffects.Copy);

            ResetDragState();
        }

        private void ResetDragState()
        {
            _draggedSpriteItem = null;
            _draggedSpriteItems = new List<SpriteItem>();
        }

        private T FindAncestor<T>(DependencyObject current) where T : class
        {
            while (current != null)
            {
                if (current is T t) return t;
                current = VisualTreeHelper.GetParent(current);
            }
            return null;
        }

        #endregion

        #region Sprite Sheet Processing

        private List<SpriteFrame> ParseSpriteSheetFile(string txtFilePath)
        {
            var frames = new List<SpriteFrame>();
            
            try
            {
                string[] lines = System.IO.File.ReadAllLines(txtFilePath);
                
                foreach (string line in lines)
                {
                    // Skip empty lines
                    if (string.IsNullOrWhiteSpace(line))
                        continue;
                    
                    // Parse line format: "filename.png = x y width height"
                    var parts = line.Split('=');
                    if (parts.Length != 2)
                        continue;
                    
                    string filename = parts[0].Trim();
                    string coordinates = parts[1].Trim();
                    
                    // Parse coordinates: "x y width height"
                    var coordParts = coordinates.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (coordParts.Length != 4)
                        continue;
                    
                    if (int.TryParse(coordParts[0], out int x) &&
                        int.TryParse(coordParts[1], out int y) &&
                        int.TryParse(coordParts[2], out int width) &&
                        int.TryParse(coordParts[3], out int height))
                    {
                        frames.Add(new SpriteFrame
                        {
                            Name = System.IO.Path.GetFileNameWithoutExtension(filename),
                            X = x,
                            Y = y,
                            Width = width,
                            Height = height
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Failed to parse Tibia sprite sheet.\n\nFile: {System.IO.Path.GetFileName(txtFilePath)}\n\nExpected format:\nsprite.png = x y width height\n\nError: {ex.Message}",
                    "Sprite Sheet Parse Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return null;
            }
            
            return frames;
        }

        private void ProcessSpriteSheetSlicing(string imagePath, List<SpriteFrame> frames, System.Windows.Point startPosition)
        {
            try
            {
                using var sourceImage = ImageSharpConverter.LoadImage(imagePath);
                if (sourceImage == null)
                {
                    MessageBox.Show(
                        $"Failed to load Tibia sprite sheet image.\n\nFile: {System.IO.Path.GetFileName(imagePath)}\n\nCheck if file exists and is a valid PNG/BMP image.",
                        "Sprite Sheet Load Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }

                System.Windows.Point currentPosition = startPosition;
                int processedFrames = 0;
                string baseFileName = System.IO.Path.GetFileNameWithoutExtension(imagePath);

                foreach (var frame in frames)
                {
                    // Create rectangle for this frame
                    var frameRect = new SixLabors.ImageSharp.Rectangle(frame.X, frame.Y, frame.Width, frame.Height);
                    
                    // Check if frame is within image bounds
                    if (frame.X < 0 || frame.Y < 0 || 
                        frame.X + frame.Width > sourceImage.Width || 
                        frame.Y + frame.Height > sourceImage.Height)
                    {
                        continue; // Skip invalid frames
                    }

                    // Crop the frame from the source image
                    using var croppedFrame = sourceImage.Clone(ctx => ctx.Crop(frameRect));
                    
                    // Standardize the frame to grid size
                    using var standardizedFrame = StandardizeSpriteToGrid(croppedFrame);
                    
                    // Add to canvas with frame name
                    string frameName = $"{baseFileName}_frame{processedFrames + 1}";
                    AddSpriteToCanvas(standardizedFrame, currentPosition, frameName);
                    
                    // Move to next position
                    currentPosition.X += _gridWidth;
                    
                    // Wrap to next row if we exceed canvas width
                    if (currentPosition.X >= CANVAS_SIZE)
                    {
                        currentPosition.X = startPosition.X;
                        currentPosition.Y += _gridHeight;
                    }
                    
                    processedFrames++;
                }

                ShowNotification($"✅ Successfully processed {processedFrames} Tibia sprite frames");
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Failed to process Tibia sprite sheet.\n\nFile: {System.IO.Path.GetFileName(imagePath)}\nFrames: {frames?.Count ?? 0}\nGrid size: {_gridWidth:F0}x{_gridHeight:F0}\n\nError: {ex.Message}",
                    "Sprite Sheet Processing Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// Extracts each frame from a loaded APNG onto the canvas (side-by-side).
        /// When the Animation Timeline tool is open, frames are also appended there.
        /// Returns the next drop position after the last placed frame.
        /// </summary>
        private System.Windows.Point ProcessApngFrameExtraction(
            SixLabors.ImageSharp.Image<Rgba32> apng,
            string imagePath,
            System.Windows.Point startPosition)
        {
            System.Windows.Point currentPosition = startPosition;
            string baseFileName = System.IO.Path.GetFileNameWithoutExtension(imagePath);
            var addedSprites = new List<System.Windows.Controls.Image>();

            int startFrame = 0;
            try
            {
                var pngMeta = SixLabors.ImageSharp.MetadataExtensions.GetPngMetadata(apng.Metadata);
                // APNG default image may be excluded from the animation sequence.
                if (!pngMeta.AnimateRootFrame && apng.Frames.Count > 1)
                    startFrame = 1;
            }
            catch
            {
                // If metadata is missing/unreadable, extract every frame.
            }

            int extracted = 0;
            for (int i = startFrame; i < apng.Frames.Count; i++)
            {
                using var frameImage = apng.Frames.CloneFrame(i);
                string frameName = $"{baseFileName}_frame{extracted + 1}";
                var sprite = AddSpriteToCanvas(frameImage, currentPosition, frameName);
                if (sprite != null)
                    addedSprites.Add(sprite);

                currentPosition.X += Math.Max(_gridWidth, frameImage.Width);
                if (currentPosition.X >= CANVAS_SIZE)
                {
                    currentPosition.X = startPosition.X;
                    currentPosition.Y += Math.Max(_gridHeight, frameImage.Height);
                }

                extracted++;
            }

            if (_isAnimationTimelineEnabled && AnimationTimelineHost != null && addedSprites.Count > 0)
            {
                if (AnimationTimelineHost.ReplaceOnAdd)
                    AnimationTimelineHost.Frames.Clear();

                foreach (var sprite in addedSprites)
                {
                    if (AnimationTimelineHost.Frames.Any(f => f.Sprite == sprite))
                        continue;
                    AnimationTimelineHost.Frames.Add(CreateTimelineFrameVm(sprite));
                }

                AnimationTimelineHost.RefreshIndexLabels();
                if (AnimationTimelineHost.Frames.Count > 0)
                    SetTimelinePlayhead(0, selectOnCanvas: false);
            }

            ShowNotification(extracted > 0
                ? $"✅ Extracted {extracted} APNG frame(s) from {baseFileName}"
                : "⚠️ No APNG frames extracted");

            return currentPosition;
        }

        private SixLabors.ImageSharp.Image<Rgba32> StandardizeSpriteToGrid(SixLabors.ImageSharp.Image<Rgba32> sourceImage)
        {
            // Round up to the nearest multiple of the project's sprite size
            // (32 for classic clients, 64 for upscaled legacy clients).
            int stdBlock = Sprite.DefaultSize;
            int standardizedWidth = ((sourceImage.Width + stdBlock - 1) / stdBlock) * stdBlock;
            int standardizedHeight = ((sourceImage.Height + stdBlock - 1) / stdBlock) * stdBlock;

            standardizedWidth = Math.Max(stdBlock, standardizedWidth);
            standardizedHeight = Math.Max(stdBlock, standardizedHeight);
            
            // Create a new image with standardized size
            var standardizedImage = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(standardizedWidth, standardizedHeight);
            
            // Fill with transparent background
            standardizedImage.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    for (int x = 0; x < row.Length; x++)
                    {
                        row[x] = new SixLabors.ImageSharp.PixelFormats.Rgba32(0, 0, 0, 0); // Transparent
                    }
                }
            });
            
            // Calculate center position to place the original image
            int centerX = (standardizedWidth - sourceImage.Width) / 2;
            int centerY = (standardizedHeight - sourceImage.Height) / 2;
            
            // Draw the original image centered in the standardized image
            standardizedImage.Mutate(ctx => ctx.DrawImage(sourceImage, new SixLabors.ImageSharp.Point(centerX, centerY), 1f));
            
            return standardizedImage;
        }

        #endregion

        #region Clipboard Operations (Copy/Paste)

        /// <summary>
        /// Copies selected sprites to internal clipboard (Ctrl+C)
        /// Preserves perfect transparency across all instances
        /// </summary>
        private void CopySelectedSprites()
        {
            var selectedSprites = _selectedElements.OfType<System.Windows.Controls.Image>().ToList();
            
            if (selectedSprites.Count == 0)
            {
                ShowNotification("⚠️ No sprites selected to copy");
                return;
            }

            try
            {
                // Calculate bounding box for relative positioning
                double minX = selectedSprites.Min(s => Canvas.GetLeft(s));
                double minY = selectedSprites.Min(s => Canvas.GetTop(s));

                // Store each sprite with relative position
                var clipboardData = new List<SpriteClipboard.ClipboardSpriteData>();
                
                foreach (var sprite in selectedSprites)
                {
                    var bitmapSource = sprite.Source as BitmapSource;
                    if (bitmapSource != null)
                    {
                        var data = new SpriteClipboard.ClipboardSpriteData
                        {
                            ImageSource = bitmapSource, // Perfect transparency preserved!
                            RelativeX = Canvas.GetLeft(sprite) - minX,
                            RelativeY = Canvas.GetTop(sprite) - minY,
                            Width = sprite.Width,
                            Height = sprite.Height
                        };
                        clipboardData.Add(data);
                    }
                }

                // Store in internal clipboard
                SpriteClipboard.SetData(clipboardData);
                
                ShowNotification($"📋 Copied {clipboardData.Count} sprite(s) - transparency preserved!");
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ Copy error: {ex.Message}");
            }
        }

        /// <summary>
        /// Cuts selected sprites to clipboard and deletes them (Ctrl+X)
        /// </summary>
        private void CutSelectedSprites()
        {
            var selectedSprites = _selectedElements.OfType<System.Windows.Controls.Image>().ToList();
            
            if (selectedSprites.Count == 0)
            {
                ShowNotification("⚠️ No sprites selected to cut");
                return;
            }

            // First copy to clipboard
            CopySelectedSprites();
            
            // Then delete (which creates undo command)
            DeleteTool_Click(null, null);
        }

        /// <summary>
        /// Pastes sprites from internal clipboard (Ctrl+V)
        /// Perfect transparency preserved across all instances
        /// </summary>
        private void PasteSprites()
        {
            try
            {
                if (!SpriteClipboard.HasData)
                {
                    ShowNotification("⚠️ No sprites in clipboard");
                    return;
                }

                // Get clipboard data
                var clipboardData = SpriteClipboard.GetData();
                
                // Get paste position (mouse or default)
                double pasteX = 100;
                double pasteY = 100;
                
                try
                {
                    var mousePos = Mouse.GetPosition(SpriteCanvas);
                    if (mousePos.X >= 0 && mousePos.Y >= 0 && mousePos.X < CANVAS_SIZE && mousePos.Y < CANVAS_SIZE)
                    {
                        pasteX = mousePos.X;
                        pasteY = mousePos.Y;
                    }
                }
                catch
                {
                    // Use default position
                }

                // Paste all sprites with relative positioning
                var pastedSprites = new List<System.Windows.Controls.Image>();
                
                foreach (var data in clipboardData)
                {
                    // Create new sprite from clipboard data - PERFECT transparency!
                    var newSprite = CreatePixelArtImage(data.ImageSource, (int)data.Width, (int)data.Height);
                    
                    // Position at paste location + relative offset
                    double finalX = pasteX + data.RelativeX;
                    double finalY = pasteY + data.RelativeY;
                    SetCanvasPosition(newSprite, finalX, finalY, clampToBounds: true);
                    
                    // Add to canvas
                    SpriteCanvas.Children.Add(newSprite);
                    AddSpriteToList(newSprite);
                    pastedSprites.Add(newSprite);
                    
                    // Create undo command
                    var command = new AddSpriteCommand(newSprite, "Clipboard", this);
                    _undoRedoManager.AddCommand(command);
                }

                // Select all pasted sprites
                ClearAllSelections();
                foreach (var sprite in pastedSprites)
                {
                    AddToSelection(sprite);
                }
                
                ShowNotification($"📋 Pasted {pastedSprites.Count} sprite(s) - transparency perfect!");
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ Paste error: {ex.Message}");
            }
        }

        #endregion

        #region Flip/Rotate Operations

        // UI Button Click Handlers
        private void FlipHorizontalTool_Click(object sender, RoutedEventArgs e) 
        {
            DeselectAllTools();
            FlipHorizontal();
        }
        private void FlipVerticalTool_Click(object sender, RoutedEventArgs e) 
        {
            DeselectAllTools();
            FlipVertical();
        }
        private void Rotate90CWTool_Click(object sender, RoutedEventArgs e) 
        {
            DeselectAllTools();
            Rotate90CW();
        }
        private void Rotate90CCWTool_Click(object sender, RoutedEventArgs e) 
        {
            DeselectAllTools();
            Rotate90CCW();
        }
        private void Rotate45Tool_Click(object sender, RoutedEventArgs e) 
        {
            DeselectAllTools();
            RotateByAngle(45f);
        }
        private void Rotate45CCWTool_Click(object sender, RoutedEventArgs e) 
        {
            DeselectAllTools();
            RotateByAngle(-45f);
        }
        private void RotateAngleTool_Click(object sender, RoutedEventArgs e)
        {
            DeselectAllTools();
            if (!_selectedElements.OfType<System.Windows.Controls.Image>().Any())
            {
                ShowNotification("⚠️ No sprites selected to rotate");
                return;
            }

            if (RotateAngleInput != null)
                RotateAngleInput.Value = _lastRotateAngleDegrees;
            if (RotateAngleDialogHost != null)
                RotateAngleDialogHost.IsOpen = true;
        }

        private void RotateAngleOkButton_Click(object sender, RoutedEventArgs e)
        {
            double? value = RotateAngleInput?.Value;
            if (value == null || Math.Abs(value.Value) < 0.0001)
            {
                ShowNotification("⚠️ Enter a non-zero angle in degrees");
                return;
            }

            // Normalize into (-360, 360) for display/history; DLL accepts any float.
            float angle = (float)(value.Value % 360.0);
            if (Math.Abs(angle) < 0.0001f)
            {
                ShowNotification("⚠️ Angle wraps to 0° — nothing to rotate");
                return;
            }

            _lastRotateAngleDegrees = angle;
            if (RotateAngleDialogHost != null)
                RotateAngleDialogHost.IsOpen = false;

            RotateByAngle(angle);
        }

        /// <summary>
        /// Flips selected sprites horizontally (mirror) - perfect for Tibia walk animations
        /// </summary>
        private void FlipHorizontal()
        {
            var selectedSprites = _selectedElements.OfType<System.Windows.Controls.Image>().ToList();
            
            if (selectedSprites.Count == 0)
            {
                ShowNotification("⚠️ No sprites selected to flip");
                return;
            }

            ApplyTransformation(selectedSprites, "Flip Horizontal", image => 
                image.Clone(ctx => ctx.Flip(SixLabors.ImageSharp.Processing.FlipMode.Horizontal)));
        }

        /// <summary>
        /// Flips selected sprites vertically
        /// </summary>
        private void FlipVertical()
        {
            var selectedSprites = _selectedElements.OfType<System.Windows.Controls.Image>().ToList();
            
            if (selectedSprites.Count == 0)
            {
                ShowNotification("⚠️ No sprites selected to flip");
                return;
            }

            ApplyTransformation(selectedSprites, "Flip Vertical", image => 
                image.Clone(ctx => ctx.Flip(SixLabors.ImageSharp.Processing.FlipMode.Vertical)));
        }

        /// <summary>
        /// Rotates selected sprites 90° clockwise
        /// </summary>
        private void Rotate90CW()
        {
            var selectedSprites = _selectedElements.OfType<System.Windows.Controls.Image>().ToList();
            
            if (selectedSprites.Count == 0)
            {
                ShowNotification("⚠️ No sprites selected to rotate");
                return;
            }

            ApplyTransformation(selectedSprites, "Rotate 90° CW", image => 
                image.Clone(ctx => ctx.Rotate(90)));
        }

        /// <summary>
        /// Rotates selected sprites 90° counter-clockwise
        /// </summary>
        private void Rotate90CCW()
        {
            var selectedSprites = _selectedElements.OfType<System.Windows.Controls.Image>().ToList();
            
            if (selectedSprites.Count == 0)
            {
                ShowNotification("⚠️ No sprites selected to rotate");
                return;
            }

            ApplyTransformation(selectedSprites, "Rotate 90° CCW", image => 
                image.Clone(ctx => ctx.Rotate(270)));
        }

        /// <summary>
        /// Rotates selected sprites by an arbitrary angle using the Rotsprite algorithm.
        /// Positive degrees = clockwise, negative = counter-clockwise.
        /// </summary>
        private void RotateByAngle(float degrees)
        {
            var selectedSprites = _selectedElements.OfType<System.Windows.Controls.Image>().ToList();

            if (selectedSprites.Count == 0)
            {
                ShowNotification("⚠️ No sprites selected to rotate");
                return;
            }

            if (Math.Abs(degrees) < 0.0001f)
            {
                ShowNotification("⚠️ Angle is 0° — nothing to rotate");
                return;
            }

            string label = FormatRotateAngleLabel(degrees);

            try
            {
                var oldSources = new List<BitmapSource>();
                var newSources = new List<BitmapSource>();
                var transformedSprites = new List<System.Windows.Controls.Image>();

                foreach (var sprite in selectedSprites)
                {
                    var oldSource = sprite.Source as BitmapSource;
                    if (oldSource == null) continue;

                    var rgbaBytes = BitmapSourceToRgba8888(oldSource);
                    if (rgbaBytes == null) continue;

                    int bufferSize = RotspriteDll.get_rotated_sprite_size(
                        oldSource.PixelWidth, oldSource.PixelHeight, degrees);
                    if (bufferSize <= 0)
                    {
                        ShowNotification("❌ Failed to calculate rotated sprite size");
                        continue;
                    }

                    var outputBuffer = new byte[bufferSize];

                    unsafe
                    {
                        fixed (byte* inputPtr = rgbaBytes)
                        fixed (byte* outputPtr = outputBuffer)
                        {
                            int result = RotspriteDll.rotate_sprite(
                                new IntPtr(inputPtr),
                                oldSource.PixelWidth,
                                oldSource.PixelHeight,
                                degrees,
                                new IntPtr(outputPtr)
                            );

                            if (result <= 0)
                                continue;

                            int rotatedHeight = bufferSize / (result * 4);
                            var rotatedSource = Rgba8888ToBitmapSource(outputBuffer, result, rotatedHeight);
                            if (rotatedSource == null)
                                continue;

                            oldSources.Add(oldSource);
                            sprite.Source = rotatedSource;
                            sprite.Width = result;
                            sprite.Height = rotatedHeight;
                            newSources.Add(rotatedSource);
                            transformedSprites.Add(sprite);
                            UpdateSpriteItemFromCanvas(sprite);
                        }
                    }
                }

                if (newSources.Count > 0)
                {
                    var command = new FlipRotateCommand(
                        transformedSprites, oldSources, newSources, label, this);
                    _undoRedoManager.AddCommand(command);
                    ShowNotification($"✅ {label}: {newSources.Count} sprite(s)");
                }
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ {label} error: {ex.Message}");
            }
        }

        private static string FormatRotateAngleLabel(float degrees)
        {
            string pretty = degrees % 1f == 0f
                ? ((int)degrees).ToString(System.Globalization.CultureInfo.InvariantCulture)
                : degrees.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            return $"Rotate {pretty}° (Rotsprite)";
        }

        /// <summary>
        /// Converts BitmapSource to RGBA8888 byte array
        /// </summary>
        private byte[] BitmapSourceToRgba8888(BitmapSource bitmapSource)
        {
            try
            {
                int width = bitmapSource.PixelWidth;
                int height = bitmapSource.PixelHeight;
                
                // Convert to BGRA32 format (WPF standard)
                var bgraBitmap = new FormatConvertedBitmap(bitmapSource, PixelFormats.Bgra32, null, 0);
                
                int stride = width * 4; // BGRA32 = 4 bytes per pixel
                var bgraPixels = new byte[height * stride];
                bgraBitmap.CopyPixels(bgraPixels, stride, 0);
                
                // Convert BGRA to RGBA
                var rgbaPixels = new byte[height * stride];
                for (int i = 0; i < bgraPixels.Length; i += 4)
                {
                    rgbaPixels[i] = bgraPixels[i + 2];     // R = B
                    rgbaPixels[i + 1] = bgraPixels[i + 1]; // G = G
                    rgbaPixels[i + 2] = bgraPixels[i];     // B = R
                    rgbaPixels[i + 3] = bgraPixels[i + 3]; // A = A
                }
                
                return rgbaPixels;
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ Failed to convert BitmapSource to RGBA8888: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Converts RGBA8888 byte array to BitmapSource
        /// </summary>
        private BitmapSource Rgba8888ToBitmapSource(byte[] rgbaBytes, int width, int height)
        {
            try
            {
                // Convert RGBA to BGRA for WPF
                var bgraBytes = new byte[rgbaBytes.Length];
                for (int i = 0; i < rgbaBytes.Length; i += 4)
                {
                    bgraBytes[i] = rgbaBytes[i + 2];     // B = R
                    bgraBytes[i + 1] = rgbaBytes[i + 1]; // G = G
                    bgraBytes[i + 2] = rgbaBytes[i];     // R = B
                    bgraBytes[i + 3] = rgbaBytes[i + 3]; // A = A
                }
                
                var bitmap = BitmapSource.Create(
                    width, height,
                    96, 96, // DPI
                    PixelFormats.Bgra32, // Use BGRA32 format for WPF
                    null,
                    bgraBytes,
                    width * 4 // stride
                );
                
                bitmap.Freeze(); // Make it thread-safe
                return bitmap;
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ Failed to convert RGBA8888 to BitmapSource: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Generic transformation helper - applies ImageSharp transformation with undo support
        /// </summary>
        private void ApplyTransformation(List<System.Windows.Controls.Image> sprites, string operationName,
                                        Func<SixLabors.ImageSharp.Image<Rgba32>, SixLabors.ImageSharp.Image<Rgba32>> transform)
        {
            try
            {
                var transformedSprites = new List<System.Windows.Controls.Image>();
                var oldSources = new List<BitmapSource>();
                var newSources = new List<BitmapSource>();

                foreach (var sprite in sprites)
                {
                    var oldSource = sprite.Source as BitmapSource;
                    if (oldSource == null) continue;

                    // Convert to ImageSharp, apply transformation, convert back
                    using var imageSharp = ImageSharpConverter.FromBitmapSource(oldSource);
                    if (imageSharp != null)
                    {
                        using var transformed = transform(imageSharp);
                        var newSource = ImageSharpConverter.ToBitmapSource(transformed);
                        
                        // Update sprite pixels and layout size (90° swaps W/H)
                        sprite.Source = newSource;
                        sprite.Width = newSource.PixelWidth;
                        sprite.Height = newSource.PixelHeight;

                        transformedSprites.Add(sprite);
                        oldSources.Add(oldSource);
                        newSources.Add(newSource);
                        
                        // Update sprite list and selection border
                        UpdateSpriteItemFromCanvas(sprite);
                        if (_selectedElements.Contains(sprite))
                        {
                            UpdateSelectionBorderPublic(sprite);
                        }
                    }
                }

                // Create undo command
                if (newSources.Count > 0)
                {
                    var command = new FlipRotateCommand(transformedSprites, oldSources, newSources, operationName, this);
                    _undoRedoManager.AddCommand(command);
                    ShowNotification($"✅ {operationName}: {newSources.Count} sprite(s)");
                }
            }
            catch (Exception ex)
            {
                ShowNotification($"❌ {operationName} error: {ex.Message}");
            }
        }

        #endregion

        #region Color Adjustment (real-time HSL / ARGB)

        // Debounce interval for slider drags. Small enough to feel live, big enough
        // to coalesce rapid ValueChanged events when many sprites are selected.
        private const int COLOR_ADJUST_DEBOUNCE_MS = 20;

        private void InitializeColorAdjust()
        {
            _colorAdjustDebounceTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(COLOR_ADJUST_DEBOUNCE_MS)
            };
            _colorAdjustDebounceTimer.Tick += ColorAdjustDebounceTimer_Tick;
            // All XAML named controls are now constructed, so it's safe for
            // ColorAdjustSlider_ValueChanged to touch sibling TextBlocks.
            _colorAdjustInitialized = true;
            UpdateColorAdjustValueLabels();
            UpdateColorAdjustPanelEnabled();
        }

        /// <summary>
        /// Enables the color adjust panel only when at least one image sprite is selected.
        /// </summary>
        private void UpdateColorAdjustPanelEnabled()
        {
            if (ColorAdjustPanel == null) return;
            bool anySprite = GetColorAdjustTargetSprites().Any();
            ColorAdjustPanel.IsEnabled = anySprite;
        }

        private bool AnyColorAdjustmentActive()
        {
            return HueSlider.Value != 0
                || SaturationSlider.Value != 0
                || BrightnessSlider.Value != 0
                || ContrastSlider.Value != 0
                || RedTintSlider.Value != 0
                || GreenTintSlider.Value != 0
                || BlueTintSlider.Value != 0
                || OpacitySlider.Value != 100;
        }

        private void ResetColorAdjustSliders()
        {
            _suppressColorAdjustPreview = true;
            try
            {
                HueSlider.Value = 0;
                SaturationSlider.Value = 0;
                BrightnessSlider.Value = 0;
                ContrastSlider.Value = 0;
                RedTintSlider.Value = 0;
                GreenTintSlider.Value = 0;
                BlueTintSlider.Value = 0;
                OpacitySlider.Value = 100;
            }
            finally
            {
                _suppressColorAdjustPreview = false;
            }
            UpdateColorAdjustValueLabels();
        }

        private void UpdateColorAdjustValueLabels()
        {
            if (!_colorAdjustInitialized) return;
            HueValueText.Text = ((int)HueSlider.Value).ToString();
            SaturationValueText.Text = ((int)SaturationSlider.Value).ToString();
            BrightnessValueText.Text = ((int)BrightnessSlider.Value).ToString();
            ContrastValueText.Text = ((int)ContrastSlider.Value).ToString();
            RedTintValueText.Text = ((int)RedTintSlider.Value).ToString();
            GreenTintValueText.Text = ((int)GreenTintSlider.Value).ToString();
            BlueTintValueText.Text = ((int)BlueTintSlider.Value).ToString();
            OpacityValueText.Text = ((int)OpacitySlider.Value).ToString();
        }

        private void ColorAdjustSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            // XAML parser raises ValueChanged while the subtree is still being built,
            // before InitializeColorAdjust() runs — at that point some x:Name fields
            // (sibling TextBlocks, the debounce timer, etc.) may still be null.
            if (!_colorAdjustInitialized) return;

            UpdateColorAdjustValueLabels();
            if (_suppressColorAdjustPreview) return;
            if (ColorAdjustPanel == null || !ColorAdjustPanel.IsEnabled) return;

            // Start a new session if needed (snapshot originals once per session)
            if (!_colorAdjustSessionActive)
                BeginColorAdjustSession();

            // Debounce preview refresh
            _colorAdjustDebounceTimer.Stop();
            _colorAdjustDebounceTimer.Start();
        }

        private void ColorAdjustDebounceTimer_Tick(object sender, EventArgs e)
        {
            _colorAdjustDebounceTimer.Stop();
            RefreshColorAdjustPreview();
        }

        /// <summary>
        /// Captures the current Source of every selected sprite so we can re-apply
        /// adjustments from the original pixels on every preview refresh
        /// (this prevents drift/compounding as sliders move).
        /// </summary>
        private IEnumerable<System.Windows.Controls.Image> GetColorAdjustTargetSprites()
        {
            var targets = new HashSet<System.Windows.Controls.Image>(
                _selectedElements.OfType<System.Windows.Controls.Image>().Where(IsInteractableSpriteImage));
            foreach (var sprite in _pixelSelectionMasks.Keys)
            {
                if (IsInteractableSpriteImage(sprite))
                    targets.Add(sprite);
            }
            return targets;
        }

        private void BeginColorAdjustSession()
        {
            _colorAdjustOriginals.Clear();
            foreach (var sprite in GetColorAdjustTargetSprites())
            {
                if (sprite.Source is BitmapSource bs)
                    _colorAdjustOriginals[sprite] = bs;
            }
            _colorAdjustSessionActive = _colorAdjustOriginals.Count > 0;
        }

        /// <summary>
        /// Re-computes preview BitmapSources for every sprite in the active session
        /// using the current slider values and assigns them to sprite.Source.
        /// Does NOT touch the undo stack.
        /// </summary>
        private void RefreshColorAdjustPreview()
        {
            if (!_colorAdjustSessionActive) return;

            float hueDeg          = (float)HueSlider.Value;
            float satFactor       = 1f + (float)(SaturationSlider.Value / 100.0);
            float brightnessFact  = 1f + (float)(BrightnessSlider.Value / 100.0);
            float contrastFact    = 1f + (float)(ContrastSlider.Value / 100.0);
            int   rOffset         = (int)Math.Round(RedTintSlider.Value   * 255.0 / 100.0);
            int   gOffset         = (int)Math.Round(GreenTintSlider.Value * 255.0 / 100.0);
            int   bOffset         = (int)Math.Round(BlueTintSlider.Value  * 255.0 / 100.0);
            float alphaFactor     = (float)(OpacitySlider.Value / 100.0);

            foreach (var kv in _colorAdjustOriginals)
            {
                var sprite = kv.Key;
                var original = kv.Value;
                if (original == null) continue;

                try
                {
                    _pixelSelectionMasks.TryGetValue(sprite, out var mask);
                    var adjusted = ApplyColorAdjustment(
                        original,
                        hueDeg, satFactor, brightnessFact, contrastFact,
                        rOffset, gOffset, bOffset, alphaFactor,
                        mask);
                    sprite.Source = adjusted;
                    UpdateSpriteItemFromCanvas(sprite);
                }
                catch (Exception ex)
                {
                    MainWindow.Log($"Color adjust preview failed: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Produces a new BitmapSource with the given HSL / channel-offset / alpha
        /// adjustments applied to the supplied source. The source is untouched.
        /// </summary>
        private static BitmapSource ApplyColorAdjustment(
            BitmapSource source,
            float hueDegrees, float saturationFactor,
            float brightnessFactor, float contrastFactor,
            int rOffset, int gOffset, int bOffset,
            float alphaFactor,
            PixelSelectionMask mask = null)
        {
            using var original = ImageSharpConverter.FromBitmapSource(source);
            if (original == null) return source;

            using var adjusted = original.Clone();
            ApplyColorAdjustmentToImage(
                adjusted,
                hueDegrees, saturationFactor, brightnessFactor, contrastFactor,
                rOffset, gOffset, bOffset, alphaFactor);

            if (mask == null || mask.Count == 0)
                return ImageSharpConverter.ToBitmapSource(adjusted);

            using var output = original.Clone();
            for (int y = 0; y < output.Height; y++)
            for (int x = 0; x < output.Width; x++)
            {
                if (mask[x, y])
                    output[x, y] = adjusted[x, y];
            }

            return ImageSharpConverter.ToBitmapSource(output);
        }

        private static void ApplyColorAdjustmentToImage(
            Image<Rgba32> image,
            float hueDegrees, float saturationFactor,
            float brightnessFactor, float contrastFactor,
            int rOffset, int gOffset, int bOffset,
            float alphaFactor)
        {
            bool anyHsl = hueDegrees != 0f
                       || saturationFactor != 1f
                       || brightnessFactor != 1f
                       || contrastFactor != 1f;
            if (anyHsl)
            {
                image.Mutate(ctx =>
                {
                    if (hueDegrees != 0f)       ctx.Hue(hueDegrees);
                    if (saturationFactor != 1f) ctx.Saturate(saturationFactor);
                    if (brightnessFactor != 1f) ctx.Brightness(brightnessFactor);
                    if (contrastFactor != 1f)   ctx.Contrast(contrastFactor);
                });
            }

            bool anyChannel = rOffset != 0 || gOffset != 0 || bOffset != 0 || alphaFactor != 1f;

            if (anyHsl || anyChannel)
            {
                image.ProcessPixelRows(accessor =>
                {
                    for (int y = 0; y < accessor.Height; y++)
                    {
                        var row = accessor.GetRowSpan(y);
                        for (int x = 0; x < row.Length; x++)
                        {
                            var p = row[x];

                            if (p.A == 0)
                            {
                                row[x] = new Rgba32(0, 0, 0, 0);
                                continue;
                            }

                            int r = p.R + rOffset;
                            int g = p.G + gOffset;
                            int b = p.B + bOffset;
                            int a = (int)Math.Round(p.A * alphaFactor);

                            if (r < 0) r = 0; else if (r > 255) r = 255;
                            if (g < 0) g = 0; else if (g > 255) g = 255;
                            if (b < 0) b = 0; else if (b > 255) b = 255;
                            if (a < 0) a = 0; else if (a > 255) a = 255;

                            row[x] = new Rgba32((byte)r, (byte)g, (byte)b, (byte)a);
                        }
                    }
                });
            }
        }

        /// <summary>
        /// Commits the currently-previewed adjustments to the undo stack and ends the session.
        /// Sprites keep their current (previewed) Source; the command stores before/after pairs
        /// so PerformUndo restores the originals.
        /// </summary>
        private void CommitColorAdjustSession(bool resetSlidersAfter = true)
        {
            if (!_colorAdjustSessionActive) return;
            _colorAdjustDebounceTimer.Stop();

            var sprites = new List<System.Windows.Controls.Image>();
            var oldSources = new List<BitmapSource>();
            var newSources = new List<BitmapSource>();

            foreach (var kv in _colorAdjustOriginals)
            {
                var sprite = kv.Key;
                var oldSrc = kv.Value;
                var newSrc = sprite.Source as BitmapSource;
                if (oldSrc == null || newSrc == null) continue;
                if (ReferenceEquals(oldSrc, newSrc)) continue; // nothing changed for this sprite

                sprites.Add(sprite);
                oldSources.Add(oldSrc);
                newSources.Add(newSrc);
            }

            if (sprites.Count > 0)
            {
                var command = new ColorAdjustCommand(sprites, oldSources, newSources, this);
                _undoRedoManager.AddCommand(command);
                ShowNotification($"✅ Color adjust: {sprites.Count} sprite(s)");
            }

            _colorAdjustOriginals.Clear();
            _colorAdjustSessionActive = false;

            if (resetSlidersAfter)
                ResetColorAdjustSliders();
        }

        /// <summary>
        /// Abandons the active session and restores every sprite's original Source.
        /// No undo command is pushed.
        /// </summary>
        private void CancelColorAdjustSession(bool resetSlidersAfter = true)
        {
            if (!_colorAdjustSessionActive)
            {
                if (resetSlidersAfter) ResetColorAdjustSliders();
                return;
            }
            _colorAdjustDebounceTimer.Stop();

            foreach (var kv in _colorAdjustOriginals)
            {
                var sprite = kv.Key;
                var original = kv.Value;
                if (original == null) continue;
                sprite.Source = original;
                UpdateSpriteItemFromCanvas(sprite);
            }

            _colorAdjustOriginals.Clear();
            _colorAdjustSessionActive = false;

            if (resetSlidersAfter)
                ResetColorAdjustSliders();
        }

        /// <summary>
        /// Called whenever the sprite selection changes. Discards any in-progress
        /// preview unless the user explicitly clicked Apply.
        /// </summary>
        private void HandleSelectionChangedForColorAdjust()
        {
            if (_colorAdjustSessionActive)
                CancelColorAdjustSession(resetSlidersAfter: true);
            UpdateColorAdjustPanelEnabled();
        }

        private void ColorAdjustApplyButton_Click(object sender, RoutedEventArgs e)
        {
            if (_colorAdjustSessionActive && AnyColorAdjustmentActive())
                CommitColorAdjustSession(resetSlidersAfter: true);
            else
                ResetColorAdjustSliders();
        }

        private void ColorAdjustResetButton_Click(object sender, RoutedEventArgs e)
        {
            CancelColorAdjustSession(resetSlidersAfter: true);
        }

        #endregion

        #region Undo/Redo Operations

        /// <summary>
        /// Performs undo operation (Ctrl+Z)
        /// </summary>
        public void PerformUndo()
        {
            string description = _undoRedoManager.Undo();
            if (description != null)
            {
                ShowNotification($"⏪ Undo: {description}");
            }
            else
            {
                ShowNotification("ℹ️ Nothing to undo");
            }
        }

        /// <summary>
        /// Performs redo operation (Ctrl+Y)
        /// </summary>
        public void PerformRedo()
        {
            string description = _undoRedoManager.Redo();
            if (description != null)
            {
                ShowNotification($"⏩ Redo: {description}");
            }
            else
            {
                ShowNotification("ℹ️ Nothing to redo");
            }
        }

        /// <summary>
        /// Updates all selection borders for selected elements
        /// </summary>
        public void UpdateAllSelectionBorders()
        {
            foreach (var element in _selectedElements)
            {
                UpdateSelectionBorder(element);
            }
        }

        /// <summary>
        /// Removes selection border for a specific element
        /// </summary>
        public void RemoveSelectionBorder(UIElement element)
        {
            int index = _selectedElements.IndexOf(element);
            if (index >= 0 && index < _selectionBorders.Count)
            {
                var border = _selectionBorders[index];
                SpriteCanvas.Children.Remove(border);
                _selectionBorders.RemoveAt(index);
                _selectedElements.RemoveAt(index);
            }
        }

        private void StandardizeRadio_Checked(object sender, RoutedEventArgs e)
        {
            // Add null checks to prevent exceptions
            if (CustomSizePanel == null || StandardizeWidthTextBox == null || StandardizeHeightTextBox == null)
                return;
                
            if (sender == StandardizeCustomRadio)
            {
                CustomSizePanel.IsEnabled = true;
                StandardizeWidthTextBox.Focus();
                StandardizeWidthTextBox.SelectAll();
            }
            else
            {
                // Auto and Trim do not use custom size inputs
                CustomSizePanel.IsEnabled = false;
            }
        }

        private void StandardizeOkButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Add null checks to prevent exceptions
                if (StandardizeAutoRadio == null || StandardizeWidthTextBox == null || StandardizeHeightTextBox == null)
                {
                    MessageBox.Show("Dialog elements not properly initialized.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                bool trimMode = StandardizeTrimRadio?.IsChecked == true;
                int targetWidth = 0;
                int targetHeight = 0;

                if (!trimMode)
                {
                    if (StandardizeAutoRadio.IsChecked == true)
                    {
                        // Auto: one canvas size that fits every selected sprite (max W/H, ceil to sprite block)
                        if (!TryGetAutoStandardizeSizeForSelection(out targetWidth, out targetHeight))
                        {
                            MessageBox.Show("Could not read sizes for the selected sprites.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }
                    }
                    else
                    {
                        // Custom mode: validate and use specified dimensions
                        if (!int.TryParse(StandardizeWidthTextBox.Text, out targetWidth) || targetWidth < 1)
                        {
                            MessageBox.Show("Please enter a valid width (minimum 1 pixel).", "Invalid Input", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        
                        if (!int.TryParse(StandardizeHeightTextBox.Text, out targetHeight) || targetHeight < 1)
                        {
                            MessageBox.Show("Please enter a valid height (minimum 1 pixel).", "Invalid Input", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                    }
                }
                
                // Perform standardization on all selected sprites
                int processedCount = 0;
                int skippedCount = 0;
                int errorCount = 0;
                
                foreach (SpriteItem selectedSprite in SpriteListBox.SelectedItems)
                {
                    try
                    {
                        // Find the corresponding image in the canvas
                        var imageElement = FindImageElementBySpriteItem(selectedSprite);
                        if (imageElement != null && imageElement.Source is BitmapSource source)
                        {
                            // Ensure we have a proper BitmapSource for processing
                            BitmapSource oldSource = source;
                            
                            // If it's a WriteableBitmap, create a copy to avoid potential issues
                            if (source is WriteableBitmap writeableBitmap)
                            {
                                // Create a new WriteableBitmap from the existing one
                                oldSource = new WriteableBitmap(writeableBitmap);
                            }

                            if (trimMode)
                            {
                                if (TrimSprite(imageElement, oldSource))
                                    processedCount++;
                                else
                                    skippedCount++;
                            }
                            else
                            {
                                // Apply standardization to this sprite
                                StandardizeSprite(imageElement, oldSource, targetWidth, targetHeight);
                                processedCount++;
                            }
                        }
                        else
                        {
                            errorCount++;
                        }
                    }
                    catch (Exception spriteEx)
                    {
                        errorCount++;
                        // Log the error but continue processing other sprites
                        MainWindow.Log($"Failed to standardize sprite {selectedSprite.Name}: {spriteEx.Message}");
                    }
                }
                
                // Show completion notification
                if (processedCount > 0)
                {
                    if (trimMode)
                    {
                        string skipNote = skippedCount > 0 ? $", {skippedCount} already tight/empty" : "";
                        if (errorCount == 0)
                            ShowNotification($"✅ Trimmed transparent edges on {processedCount} sprite{(processedCount == 1 ? "" : "s")}{skipNote}");
                        else
                            ShowNotification($"⚠️ Trimmed {processedCount} sprite{(processedCount == 1 ? "" : "s")}, {errorCount} failed{skipNote}");
                    }
                    else if (errorCount == 0)
                    {
                        ShowNotification($"✅ Successfully standardized {processedCount} sprite{(processedCount == 1 ? "" : "s")} to {targetWidth}x{targetHeight}");
                    }
                    else
                    {
                        ShowNotification($"⚠️ Standardized {processedCount} sprite{(processedCount == 1 ? "" : "s")}, {errorCount} failed");
                    }
                }
                else if (trimMode && skippedCount > 0 && errorCount == 0)
                {
                    ShowNotification("ℹ️ No transparent edges to trim on selected sprite(s)");
                }
                else
                {
                    ShowNotification("❌ No sprites could be standardized");
                }
                
                // Close dialog
                StandardizeDialogHost.IsOpen = false;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Failed to standardize sprites.\n\nError: {ex.Message}",
                    "Sprite Standardization Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        #endregion
    }

}
