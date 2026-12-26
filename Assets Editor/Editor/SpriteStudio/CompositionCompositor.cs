using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Assets_Editor.Editor.SpriteStudio
{
    public enum CompositionBlendMode
    {
        Normal,
        Additive,
        Difference
    }

    public enum CompositionLayoutMode
    {
        /// <summary>Both slots share the same origin (stacked / blended).</summary>
        Overlap,
        /// <summary>Slot A on the left, slot B on the right.</summary>
        SideBySide
    }

    /// <summary>
    /// Composites two bitmaps into one preview image.
    /// </summary>
    public static class CompositionCompositor
    {
        public static BitmapSource Compose(
            BitmapSource layerA,
            BitmapSource layerB,
            double opacityA,
            double opacityB,
            CompositionBlendMode blend,
            CompositionLayoutMode layout = CompositionLayoutMode.Overlap,
            bool flipA = false,
            bool flipB = false)
        {
            opacityA = Math.Clamp(opacityA, 0.0, 1.0);
            opacityB = Math.Clamp(opacityB, 0.0, 1.0);

            byte[] pixelsA = null;
            byte[] pixelsB = null;
            int wA = 0, hA = 0, wB = 0, hB = 0;

            if (layerA != null)
                TryCopyBgra(layerA, out pixelsA, out wA, out hA);
            if (layerB != null)
                TryCopyBgra(layerB, out pixelsB, out wB, out hB);

            if (flipA && pixelsA != null)
                FlipHorizontalInPlace(pixelsA, wA, hA);
            if (flipB && pixelsB != null)
                FlipHorizontalInPlace(pixelsB, wB, hB);

            if (layout == CompositionLayoutMode.SideBySide)
                return ComposeSideBySide(pixelsA, wA, hA, opacityA, pixelsB, wB, hB, opacityB);

            return ComposeOverlap(pixelsA, wA, hA, opacityA, pixelsB, wB, hB, opacityB, blend);
        }

        private static BitmapSource ComposeOverlap(
            byte[] pixelsA, int wA, int hA, double opacityA,
            byte[] pixelsB, int wB, int hB, double opacityB,
            CompositionBlendMode blend)
        {
            int width = Math.Max(wA, wB);
            int height = Math.Max(hA, hB);
            if (width <= 0 || height <= 0)
                return CreateEmpty(32, 32);

            int stride = width * 4;
            var output = new byte[stride * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    GetPixel(pixelsA, wA, hA, x, y, out byte aB, out byte aG, out byte aR, out byte aA);
                    GetPixel(pixelsB, wB, hB, x, y, out byte bB, out byte bG, out byte bR, out byte bA);

                    aA = (byte)Math.Clamp((int)Math.Round(aA * opacityA), 0, 255);
                    bA = (byte)Math.Clamp((int)Math.Round(bA * opacityB), 0, 255);

                    byte outB, outG, outR, outA;
                    switch (blend)
                    {
                        case CompositionBlendMode.Additive:
                            BlendAdditive(aB, aG, aR, aA, bB, bG, bR, bA, out outB, out outG, out outR, out outA);
                            break;
                        case CompositionBlendMode.Difference:
                            BlendDifference(aB, aG, aR, aA, bB, bG, bR, bA, out outB, out outG, out outR, out outA);
                            break;
                        default:
                            BlendNormal(aB, aG, aR, aA, bB, bG, bR, bA, out outB, out outG, out outR, out outA);
                            break;
                    }

                    int i = (y * width + x) * 4;
                    output[i] = outB;
                    output[i + 1] = outG;
                    output[i + 2] = outR;
                    output[i + 3] = outA;
                }
            }

            return CreateBitmap(width, height, output);
        }

        private static BitmapSource ComposeSideBySide(
            byte[] pixelsA, int wA, int hA, double opacityA,
            byte[] pixelsB, int wB, int hB, double opacityB)
        {
            const int gap = 2;
            int width = wA + (wB > 0 || pixelsB != null ? gap + wB : 0);
            if (pixelsA == null && pixelsB != null)
                width = wB;
            int height = Math.Max(hA, hB);
            if (width <= 0 || height <= 0)
                return CreateEmpty(32, 32);

            int stride = width * 4;
            var output = new byte[stride * height];

            int offsetAY = Math.Max(0, (height - hA) / 2);
            int offsetBY = Math.Max(0, (height - hB) / 2);
            int offsetBX = pixelsA != null && wA > 0 ? wA + gap : 0;

            BlitLayer(output, width, height, pixelsA, wA, hA, 0, offsetAY, opacityA);
            BlitLayer(output, width, height, pixelsB, wB, hB, offsetBX, offsetBY, opacityB);

            // Thin seam guide between the two tiles
            if (pixelsA != null && wA > 0 && pixelsB != null && wB > 0)
            {
                for (int y = 0; y < height; y++)
                {
                    for (int gx = 0; gx < gap; gx++)
                    {
                        int x = wA + gx;
                        int i = (y * width + x) * 4;
                        output[i] = 0x55;
                        output[i + 1] = 0x55;
                        output[i + 2] = 0x55;
                        output[i + 3] = 0xFF;
                    }
                }
            }

            return CreateBitmap(width, height, output);
        }

        private static void BlitLayer(
            byte[] output, int outW, int outH,
            byte[] src, int srcW, int srcH,
            int destX, int destY, double opacity)
        {
            if (src == null || srcW <= 0 || srcH <= 0)
                return;

            for (int y = 0; y < srcH; y++)
            {
                int dy = destY + y;
                if (dy < 0 || dy >= outH)
                    continue;
                for (int x = 0; x < srcW; x++)
                {
                    int dx = destX + x;
                    if (dx < 0 || dx >= outW)
                        continue;

                    GetPixel(src, srcW, srcH, x, y, out byte b, out byte g, out byte r, out byte a);
                    a = (byte)Math.Clamp((int)Math.Round(a * opacity), 0, 255);
                    if (a == 0)
                        continue;

                    int i = (dy * outW + dx) * 4;
                    // Replace (side-by-side regions don't overlap)
                    output[i] = b;
                    output[i + 1] = g;
                    output[i + 2] = r;
                    output[i + 3] = a;
                }
            }
        }

        private static void FlipHorizontalInPlace(byte[] pixels, int width, int height)
        {
            int stride = width * 4;
            var row = new byte[stride];
            for (int y = 0; y < height; y++)
            {
                int rowStart = y * stride;
                Buffer.BlockCopy(pixels, rowStart, row, 0, stride);
                for (int x = 0; x < width; x++)
                {
                    int src = x * 4;
                    int dst = (width - 1 - x) * 4;
                    pixels[rowStart + dst] = row[src];
                    pixels[rowStart + dst + 1] = row[src + 1];
                    pixels[rowStart + dst + 2] = row[src + 2];
                    pixels[rowStart + dst + 3] = row[src + 3];
                }
            }
        }

        internal static void BlendNormal(
            byte aB, byte aG, byte aR, byte aA,
            byte bB, byte bG, byte bR, byte bA,
            out byte oB, out byte oG, out byte oR, out byte oA)
        {
            if (bA == 0)
            {
                oB = aB; oG = aG; oR = aR; oA = aA;
                return;
            }
            if (aA == 0)
            {
                oB = bB; oG = bG; oR = bR; oA = bA;
                return;
            }

            float srcA = bA / 255f;
            float dstA = aA / 255f;
            float outAf = srcA + dstA * (1f - srcA);
            if (outAf <= 0f)
            {
                oB = oG = oR = oA = 0;
                return;
            }

            oB = (byte)Math.Clamp((int)Math.Round((bB * srcA + aB * dstA * (1f - srcA)) / outAf), 0, 255);
            oG = (byte)Math.Clamp((int)Math.Round((bG * srcA + aG * dstA * (1f - srcA)) / outAf), 0, 255);
            oR = (byte)Math.Clamp((int)Math.Round((bR * srcA + aR * dstA * (1f - srcA)) / outAf), 0, 255);
            oA = (byte)Math.Clamp((int)Math.Round(outAf * 255f), 0, 255);
        }

        private static void BlendAdditive(
            byte aB, byte aG, byte aR, byte aA,
            byte bB, byte bG, byte bR, byte bA,
            out byte oB, out byte oG, out byte oR, out byte oA)
        {
            float aAf = aA / 255f;
            float bAf = bA / 255f;
            oB = (byte)Math.Clamp((int)Math.Round(aB * aAf + bB * bAf), 0, 255);
            oG = (byte)Math.Clamp((int)Math.Round(aG * aAf + bG * bAf), 0, 255);
            oR = (byte)Math.Clamp((int)Math.Round(aR * aAf + bR * bAf), 0, 255);
            oA = (byte)Math.Clamp((int)Math.Max(aA, bA), 0, 255);
        }

        private static void BlendDifference(
            byte aB, byte aG, byte aR, byte aA,
            byte bB, byte bG, byte bR, byte bA,
            out byte oB, out byte oG, out byte oR, out byte oA)
        {
            if (aA == 0 && bA == 0)
            {
                oB = oG = oR = oA = 0;
                return;
            }

            byte caB = aA > 0 ? aB : (byte)0;
            byte caG = aA > 0 ? aG : (byte)0;
            byte caR = aA > 0 ? aR : (byte)0;
            byte cbB = bA > 0 ? bB : (byte)0;
            byte cbG = bA > 0 ? bG : (byte)0;
            byte cbR = bA > 0 ? bR : (byte)0;

            oB = (byte)Math.Abs(caB - cbB);
            oG = (byte)Math.Abs(caG - cbG);
            oR = (byte)Math.Abs(caR - cbR);
            oA = 255;
        }

        private static bool TryCopyBgra(BitmapSource source, out byte[] pixels, out int width, out int height)
        {
            pixels = null;
            width = height = 0;
            try
            {
                var converted = source.Format == PixelFormats.Bgra32
                    ? source
                    : (BitmapSource)new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                width = converted.PixelWidth;
                height = converted.PixelHeight;
                if (width <= 0 || height <= 0)
                    return false;
                int stride = width * 4;
                pixels = new byte[stride * height];
                converted.CopyPixels(pixels, stride, 0);
                return true;
            }
            catch
            {
                pixels = null;
                width = height = 0;
                return false;
            }
        }

        private static void GetPixel(byte[] pixels, int width, int height, int x, int y,
            out byte b, out byte g, out byte r, out byte a)
        {
            if (pixels == null || x < 0 || y < 0 || x >= width || y >= height)
            {
                b = g = r = a = 0;
                return;
            }
            int i = (y * width + x) * 4;
            b = pixels[i];
            g = pixels[i + 1];
            r = pixels[i + 2];
            a = pixels[i + 3];
        }

        private static BitmapSource CreateBitmap(int width, int height, byte[] output)
        {
            var wb = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            wb.WritePixels(new Int32Rect(0, 0, width, height), output, width * 4, 0);
            wb.Freeze();
            return wb;
        }

        private static BitmapSource CreateEmpty(int width, int height)
        {
            var wb = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            wb.Freeze();
            return wb;
        }
    }
}
