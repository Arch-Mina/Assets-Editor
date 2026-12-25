using System;
using System.Collections.Generic;
using System.Windows;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Assets_Editor.Editor.SpriteStudio
{
    /// <summary>
    /// Boolean pixel mask for per-sprite selection in Sprite Studio.
    /// </summary>
    public sealed class PixelSelectionMask
    {
        private readonly bool[,] _mask;

        public int Width { get; }
        public int Height { get; }

        public PixelSelectionMask(int width, int height)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width));

            Width = width;
            Height = height;
            _mask = new bool[width, height];
        }

        private PixelSelectionMask(bool[,] mask)
        {
            _mask = mask;
            Width = mask.GetLength(0);
            Height = mask.GetLength(1);
        }

        public bool this[int x, int y]
        {
            get => x >= 0 && x < Width && y >= 0 && y < Height && _mask[x, y];
            set
            {
                if (x >= 0 && x < Width && y >= 0 && y < Height)
                    _mask[x, y] = value;
            }
        }

        public int Count
        {
            get
            {
                int count = 0;
                for (int x = 0; x < Width; x++)
                for (int y = 0; y < Height; y++)
                    if (_mask[x, y])
                        count++;
                return count;
            }
        }

        public static PixelSelectionMask FromFloodFill(
            Image<Rgba32> image,
            int seedX,
            int seedY,
            int tolerance,
            bool contiguous,
            bool sampleAlpha,
            byte alphaThreshold = 1)
        {
            var mask = new PixelSelectionMask(image.Width, image.Height);
            if (image.Width == 0 || image.Height == 0)
                return mask;

            seedX = Math.Clamp(seedX, 0, image.Width - 1);
            seedY = Math.Clamp(seedY, 0, image.Height - 1);

            var seed = image[seedX, seedY];
            if (seed.A < alphaThreshold)
                return mask;

            if (contiguous)
                FloodFillContiguous(image, mask, seedX, seedY, seed, tolerance, sampleAlpha, alphaThreshold);
            else
                SelectMatchingPixels(image, mask, seed, tolerance, sampleAlpha, alphaThreshold);

            return mask;
        }

        /// <summary>
        /// Selects pixels matching <paramref name="seedColor"/> on another sprite
        /// (uses <paramref name="preferredSeedX"/>/<paramref name="preferredSeedY"/> for contiguous fill when possible).
        /// </summary>
        public static PixelSelectionMask FromSeedColor(
            Image<Rgba32> image,
            Rgba32 seedColor,
            int tolerance,
            bool contiguous,
            bool sampleAlpha,
            int preferredSeedX,
            int preferredSeedY,
            byte alphaThreshold = 1)
        {
            var mask = new PixelSelectionMask(image.Width, image.Height);
            if (image.Width == 0 || image.Height == 0 || seedColor.A < alphaThreshold)
                return mask;

            preferredSeedX = Math.Clamp(preferredSeedX, 0, image.Width - 1);
            preferredSeedY = Math.Clamp(preferredSeedY, 0, image.Height - 1);

            if (contiguous)
            {
                var atPreferred = image[preferredSeedX, preferredSeedY];
                if (atPreferred.A >= alphaThreshold &&
                    ColorDistance(atPreferred, seedColor, sampleAlpha) <= tolerance)
                {
                    FloodFillContiguous(image, mask, preferredSeedX, preferredSeedY, seedColor, tolerance, sampleAlpha, alphaThreshold);
                }
                else
                {
                    SelectMatchingPixels(image, mask, seedColor, tolerance, sampleAlpha, alphaThreshold);
                }
            }
            else
            {
                SelectMatchingPixels(image, mask, seedColor, tolerance, sampleAlpha, alphaThreshold);
            }

            return mask;
        }

        public static PixelSelectionMask FromRectangle(int x, int y, int width, int height, int imageWidth, int imageHeight)
        {
            var mask = new PixelSelectionMask(imageWidth, imageHeight);
            if (width <= 0 || height <= 0)
                return mask;

            int x1 = Math.Clamp(x, 0, imageWidth - 1);
            int y1 = Math.Clamp(y, 0, imageHeight - 1);
            int x2 = Math.Clamp(x + width - 1, 0, imageWidth - 1);
            int y2 = Math.Clamp(y + height - 1, 0, imageHeight - 1);

            for (int py = y1; py <= y2; py++)
            for (int px = x1; px <= x2; px++)
                mask[px, py] = true;

            return mask;
        }

        public static PixelSelectionMask AllOpaque(Image<Rgba32> image, byte alphaThreshold = 1)
        {
            var mask = new PixelSelectionMask(image.Width, image.Height);
            for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                if (image[x, y].A >= alphaThreshold)
                    mask[x, y] = true;
            return mask;
        }

        public void Union(PixelSelectionMask other)
        {
            if (other == null || other.Width != Width || other.Height != Height)
                return;

            for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
                if (other[x, y])
                    _mask[x, y] = true;
        }

        public void Subtract(PixelSelectionMask other)
        {
            if (other == null || other.Width != Width || other.Height != Height)
                return;

            for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
                if (other[x, y])
                    _mask[x, y] = false;
        }

        public void Clear()
        {
            Array.Clear(_mask, 0, _mask.Length);
        }

        public HashSet<System.Windows.Point> ToHashSet()
        {
            var set = new HashSet<System.Windows.Point>();
            for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
                if (_mask[x, y])
                    set.Add(new System.Windows.Point(x, y));
            return set;
        }

        public System.Windows.Rect GetBounds()
        {
            int minX = Width, minY = Height, maxX = -1, maxY = -1;
            for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
            {
                if (!_mask[x, y])
                    continue;
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
            }

            if (maxX < 0)
                return System.Windows.Rect.Empty;

            return new System.Windows.Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        private static void FloodFillContiguous(
            Image<Rgba32> image,
            PixelSelectionMask mask,
            int seedX,
            int seedY,
            Rgba32 seed,
            int tolerance,
            bool sampleAlpha,
            byte alphaThreshold)
        {
            var stack = new Stack<(int x, int y)>();
            stack.Push((seedX, seedY));

            while (stack.Count > 0)
            {
                var (x, y) = stack.Pop();
                if (x < 0 || x >= image.Width || y < 0 || y >= image.Height || mask[x, y])
                    continue;

                var pixel = image[x, y];
                if (pixel.A < alphaThreshold)
                    continue;
                if (ColorDistance(pixel, seed, sampleAlpha) > tolerance)
                    continue;

                mask[x, y] = true;
                stack.Push((x + 1, y));
                stack.Push((x - 1, y));
                stack.Push((x, y + 1));
                stack.Push((x, y - 1));
            }
        }

        private static void SelectMatchingPixels(
            Image<Rgba32> image,
            PixelSelectionMask mask,
            Rgba32 seed,
            int tolerance,
            bool sampleAlpha,
            byte alphaThreshold)
        {
            for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                var pixel = image[x, y];
                if (pixel.A < alphaThreshold)
                    continue;
                if (ColorDistance(pixel, seed, sampleAlpha) <= tolerance)
                    mask[x, y] = true;
            }
        }

        private static int ColorDistance(Rgba32 a, Rgba32 b, bool sampleAlpha)
        {
            int dr = Math.Abs(a.R - b.R);
            int dg = Math.Abs(a.G - b.G);
            int db = Math.Abs(a.B - b.B);
            int dist = Math.Max(dr, Math.Max(dg, db));
            if (sampleAlpha)
                dist = Math.Max(dist, Math.Abs(a.A - b.A));
            return dist;
        }
    }
}
