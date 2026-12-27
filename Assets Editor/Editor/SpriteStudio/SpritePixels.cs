using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace Assets_Editor.Editor.SpriteStudio;

// WPF Bgra32 stores straight alpha. Keeping the same byte order lets CopyPixels
// transfer a whole image without converting or premultiplying individual colors.
public readonly struct BgraPixel(byte red, byte green, byte blue, byte alpha)
{
    public readonly byte B = blue;
    public readonly byte G = green;
    public readonly byte R = red;
    public readonly byte A = alpha;
}

public sealed class SpritePixels
{
    private readonly byte[] pixels;
    public int Width { get; }
    public int Height { get; }

    public SpritePixels(int width, int height) : this(width, height, null)
    {
    }

    private SpritePixels(int width, int height, byte[] data)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;
        int length = checked(width * height * 4);
        if (data != null && data.Length != length)
            throw new InvalidDataException("Invalid BGRA pixel buffer size.");
        pixels = data ?? new byte[length];
    }

    public Span<BgraPixel> Row(int y) =>
        MemoryMarshal.Cast<byte, BgraPixel>(pixels.AsSpan(checked(y * Width * 4), Width * 4));

    public ref BgraPixel this[int x, int y] => ref Row(y)[x];

    public static SpritePixels FromBitmapSource(BitmapSource source)
    {
        if (source == null)
            return null;
        source = AsBgra32(source);
        var image = new SpritePixels(source.PixelWidth, source.PixelHeight);
        source.CopyPixels(image.pixels, image.Width * 4, 0);
        return image;
    }

    internal static BitmapSource AsBgra32(BitmapSource source) =>
        source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

    public BitmapSource ToBitmapSource()
    {
        var bitmap = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, pixels, Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    public static SpritePixels Load(string path)
    {
        using var stream = File.OpenRead(path);
        if (AnimatedPng.IsPng(stream))
            return FromBitmapSource(BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad));

        using var image = new MagickImage(stream);
        using var data = image.GetPixels();
        return new SpritePixels(checked((int)image.Width), checked((int)image.Height),
            data.ToByteArray(PixelMapping.BGRA));
    }

    public void Save(string path)
    {
        if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            var settings = new PixelReadSettings((uint)Width, (uint)Height, StorageType.Char, PixelMapping.BGRA);
            using var image = new MagickImage(pixels, settings);
            image.Write(path);
            return;
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(ToBitmapSource()));
        using var output = File.Create(path);
        encoder.Save(output);
    }

    public SpritePixels Clone()
    {
        return new SpritePixels(Width, Height, (byte[])pixels.Clone());
    }

    public SpritePixels Crop(Rectangle area)
    {
        if (!new Rectangle(0, 0, Width, Height).Contains(area))
            throw new ArgumentOutOfRangeException(nameof(area));
        var result = new SpritePixels(area.Width, area.Height);
        for (int y = 0; y < area.Height; y++)
            Row(area.Y + y).Slice(area.X, area.Width).CopyTo(result.Row(y));
        return result;
    }

    public void Draw(SpritePixels source, int x, int y, bool replace = false)
    {
        int left = Math.Max(0, x);
        int right = Math.Min(Width, x + source.Width);
        if (right <= left)
            return;
        int bottom = Math.Min(Height, y + source.Height);
        for (int row = Math.Max(0, y); row < bottom; row++)
        {
            var input = source.Row(row - y).Slice(left - x, right - left);
            var target = Row(row).Slice(left, input.Length);
            if (replace)
            {
                input.CopyTo(target);
                continue;
            }

            for (int col = 0; col < input.Length; col++)
            {
                var foreground = input[col];
                if (foreground.A == 0)
                    continue;
                var background = target[col];
                if (foreground.A == 255 || background.A == 0)
                {
                    target[col] = foreground;
                    continue;
                }
                CompositionCompositor.BlendNormal(
                    background.B, background.G, background.R, background.A,
                    foreground.B, foreground.G, foreground.R, foreground.A,
                    out byte b, out byte g, out byte r, out byte a);
                target[col] = new BgraPixel(r, g, b, a);
            }
        }
    }

    public SpritePixels Flip(bool horizontal)
    {
        var result = new SpritePixels(Width, Height);
        for (int y = 0; y < Height; y++)
        {
            var row = result.Row(horizontal ? y : Height - 1 - y);
            Row(y).CopyTo(row);
            if (horizontal)
                row.Reverse();
        }
        return result;
    }

    public SpritePixels RotateQuarterTurn(bool clockwise)
    {
        var result = new SpritePixels(Height, Width);
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            if (clockwise)
                result[Height - 1 - y, x] = this[x, y];
            else
                result[y, Width - 1 - x] = this[x, y];
        }
        return result;
    }
}
