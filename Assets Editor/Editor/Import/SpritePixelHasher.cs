using Efundies;
using System;
using System.Drawing;
using System.Security.Cryptography;

namespace Assets_Editor.Editor.Import
{
    /// <summary>
    /// Canonical sprite MD5: Y-flipped BGRA with fully transparent pixels
    /// normalized to the same magenta-key replacement used by the old Compare path.
    /// </summary>
    internal static class SpritePixelHasher
    {
        public static byte[] HashBitmap(Bitmap bitmap)
        {
            var locked = new LockBitmap(bitmap);
            locked.LockBits();
            try
            {
                return HashTile(locked, 0, 0, bitmap.Width, bitmap.Height);
            }
            finally
            {
                locked.UnlockBits();
            }
        }

        public static byte[] HashTile(LockBitmap atlas, int originX, int originY, int width, int height)
        {
            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            Span<byte> size = stackalloc byte[8];
            BitConverter.TryWriteBytes(size, width);
            BitConverter.TryWriteBytes(size[4..], height);
            md5.AppendData(size);

            if (atlas.Depth == 32)
                AppendFlippedBgra(md5, atlas, originX, originY, width, height);
            else
                AppendFlippedPixels(md5, atlas, originX, originY, width, height);
            return md5.GetHashAndReset();
        }

        private static void AppendFlippedBgra(
            IncrementalHash md5, LockBitmap atlas, int originX, int originY, int width, int height)
        {
            byte[] pixels = atlas.Pixels;
            byte[] row = new byte[width * 4];
            for (int y = height - 1; y >= 0; y--)
            {
                int srcY = originY + y;
                for (int x = 0; x < width; x++)
                {
                    int i = ((srcY * atlas.Width) + originX + x) * 4;
                    byte b = 0, g = 0, r = 0, a = 0;
                    if (i >= 0 && i + 3 < pixels.Length)
                    {
                        b = pixels[i];
                        g = pixels[i + 1];
                        r = pixels[i + 2];
                        a = pixels[i + 3];
                    }
                    NormalizeTransparent(ref b, ref g, ref r, a);

                    int o = x * 4;
                    row[o] = b;
                    row[o + 1] = g;
                    row[o + 2] = r;
                    row[o + 3] = 0;
                }
                md5.AppendData(row);
            }
        }

        private static void AppendFlippedPixels(
            IncrementalHash md5, LockBitmap atlas, int originX, int originY, int width, int height)
        {
            byte[] pixel = new byte[4];
            for (int y = height - 1; y >= 0; y--)
            {
                for (int x = 0; x < width; x++)
                {
                    Color color = atlas.GetPixel(originX + x, originY + y);
                    byte b = color.B, g = color.G, r = color.R;
                    NormalizeTransparent(ref b, ref g, ref r, color.A);
                    pixel[0] = b;
                    pixel[1] = g;
                    pixel[2] = r;
                    pixel[3] = 0;
                    md5.AppendData(pixel);
                }
            }
        }

        private static void NormalizeTransparent(ref byte b, ref byte g, ref byte r, byte a)
        {
            if (a == 0 && r == 0 && g == 0 && b == 0)
            {
                b = 17;
                g = 17;
                r = 17;
            }
        }
    }
}
