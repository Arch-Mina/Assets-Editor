using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Assets_Editor
{
    public class Sprite
    {

        public Sprite()
        {
            ID = 0;
            Size = 0;
            CompressedPixels = null;
            Transparent = false;
            MemoryStream = new MemoryStream();
        }

        public const byte DefaultSize = 32;
        public const ushort RGBPixelsDataSize = 3072; // 32*32*3
        public const ushort ARGBPixelsDataSize = 4096; // 32*32*4

        public uint ID { get; set; }
        public uint Size { get; set; }
        public byte[] CompressedPixels { get; set; }
        public bool Transparent { get; set; }
        public MemoryStream MemoryStream { get; set; }

        private static byte[] BlankRGBSprite = new byte[RGBPixelsDataSize];
        private static byte[] BlankARGBSprite = new byte[ARGBPixelsDataSize];
        private static readonly Rectangle Rect = new(0, 0, DefaultSize, DefaultSize);

        public byte[] GetPixels()
        {
            if (CompressedPixels == null || CompressedPixels.Length != Size)
            {
                return BlankARGBSprite;
            }

            int read = 0;
            int write = 0;
            int pos = 0;
            int transparentPixels = 0;
            int coloredPixels = 0;
            int length = CompressedPixels.Length;
            byte bitPerPixel = (byte)(Transparent ? 4 : 3);
            byte[] pixels = new byte[ARGBPixelsDataSize];

            for (read = 0; read < length; read += 4 + (bitPerPixel * coloredPixels))
            {
                transparentPixels = CompressedPixels[pos++] | CompressedPixels[pos++] << 8;
                coloredPixels = CompressedPixels[pos++] | CompressedPixels[pos++] << 8;

                if (write + (transparentPixels * 4) <= pixels.Length)
                {
                    for (int i = 0; i < transparentPixels; i++)
                    {
                        pixels[write++] = 0x00; // Blue
                        pixels[write++] = 0x00; // Green
                        pixels[write++] = 0x00; // Red
                        pixels[write++] = 0x00; // Alpha
                    }
                }
                else
                {
                    // Log an error message or handle the issue as appropriate
                }

                if (write + (coloredPixels * 4) <= pixels.Length && pos + (coloredPixels * (Transparent ? 4 : 3)) <= CompressedPixels.Length)
                {
                    for (int i = 0; i < coloredPixels; i++)
                    {
                        byte red = CompressedPixels[pos++];
                        byte green = CompressedPixels[pos++];
                        byte blue = CompressedPixels[pos++];
                        byte alpha = Transparent ? CompressedPixels[pos++] : (byte)0xFF;

                        pixels[write++] = blue;
                        pixels[write++] = green;
                        pixels[write++] = red;
                        pixels[write++] = alpha;
                    }
                }
                else
                {
                    // Log an error message or handle the issue as appropriate
                }
            }

            // Fills the remaining pixels
            while (write < ARGBPixelsDataSize)
            {
                pixels[write++] = 0x00; // Blue
                pixels[write++] = 0x00; // Green
                pixels[write++] = 0x00; // Red
                pixels[write++] = 0x00; // Alpha
            }

            return pixels;
        }

        public Bitmap GetBitmap()
        {
            Bitmap bitmap = new Bitmap(DefaultSize, DefaultSize, PixelFormat.Format32bppArgb);
            byte[] pixels = GetPixels();

            if (pixels != null)
            {
                BitmapData bitmapData = bitmap.LockBits(Rect, ImageLockMode.ReadWrite, bitmap.PixelFormat);
                Marshal.Copy(pixels, 0, bitmapData.Scan0, pixels.Length);
                bitmap.UnlockBits(bitmapData);
            }

            return bitmap;
        }
        public static void CreateBlankSprite()
        {
            for (short i = 0; i < RGBPixelsDataSize; i++)
            {
                BlankRGBSprite[i] = 0x11;
            }

            for (short i = 0; i < ARGBPixelsDataSize; i++)
            {
                BlankARGBSprite[i] = 0x11;
            }
        }
        
        public static byte[] CompressBitmap(Bitmap bitmap, bool transparent)
        {
            if (bitmap == null)
            {
                throw new ArgumentNullException(nameof(bitmap));
            }

            BitmapData bitmapData = bitmap.LockBits(Rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            byte[] pixels = new byte[ARGBPixelsDataSize];
            Marshal.Copy(bitmapData.Scan0, pixels, 0, ARGBPixelsDataSize);
            bitmap.UnlockBits(bitmapData);

            return CompressPixelsBGRA(pixels, transparent);
        }
        public static byte[] CompressPixelsBGRA(byte[] pixels, bool transparent)
        {
            if (pixels == null)
            {
                throw new ArgumentNullException(nameof(pixels));
            }

            if (pixels.Length != ARGBPixelsDataSize)
            {
                throw new Exception("Invalid pixels data size");
            }

            byte[] compressedPixels;

            using (BinaryWriter writer = new(new MemoryStream()))
            {
                int read = 0;
                int alphaCount = 0;
                ushort chunkSize = 0;
                long coloredPos = 0;
                long finishOffset = 0;
                int length = pixels.Length / 4;
                int index = 0;

                while (index < length)
                {
                    chunkSize = 0;

                    // Read transparent pixels
                    while (index < length)
                    {
                        read = (index * 4) + 3;

                        // alpha
                        if (pixels[read++] != 0)
                        {
                            break;
                        }

                        alphaCount++;
                        chunkSize++;
                        index++;
                    }

                    // Read colored pixels
                    if (alphaCount < length && index < length)
                    {
                        writer.Write(chunkSize); // Writes the length of the transparent pixels
                        coloredPos = writer.BaseStream.Position; // Save colored position
                        writer.BaseStream.Seek(2, SeekOrigin.Current); // Skip colored position
                        chunkSize = 0;

                        while (index < length)
                        {
                            read = index * 4;

                            byte blue = pixels[read++];
                            byte green = pixels[read++];
                            byte red = pixels[read++];
                            byte alpha = pixels[read++];

                            if (alpha == 0)
                            {
                                break;
                            }

                            writer.Write(red);
                            writer.Write(green);
                            writer.Write(blue);

                            if (transparent)
                            {
                                writer.Write(alpha);
                            }

                            chunkSize++;
                            index++;
                        }

                        finishOffset = writer.BaseStream.Position;
                        writer.BaseStream.Seek(coloredPos, SeekOrigin.Begin); // Go back to chunksize indicator
                        writer.Write(chunkSize); // Writes the length of he colored pixels
                        writer.BaseStream.Seek(finishOffset, SeekOrigin.Begin);
                    }
                }

                compressedPixels = ((MemoryStream)writer.BaseStream).ToArray();
            }

            return compressedPixels;
        }

        public static byte[] CompressPixelsARGB(byte[] pixels, bool transparent)
        {
            if (pixels == null)
            {
                throw new ArgumentNullException(nameof(pixels));
            }

            if (pixels.Length != ARGBPixelsDataSize)
            {
                throw new Exception("Invalid pixels data size");
            }

            byte[] compressedPixels;

            using (BinaryWriter writer = new BinaryWriter(new MemoryStream()))
            {
                int read = 0;
                int alphaCount = 0;
                ushort chunkSize = 0;
                long coloredPos = 0;
                long finishOffset = 0;
                int length = pixels.Length / 4;
                int index = 0;

                while (index < length)
                {
                    chunkSize = 0;

                    // Read transparent pixels
                    while (index < length)
                    {
                        read = index * 4;

                        byte alpha = pixels[read++];
                        read += 3;

                        if (alpha != 0)
                        {
                            break;
                        }

                        alphaCount++;
                        chunkSize++;
                        index++;
                    }

                    // Read colored pixels
                    if (alphaCount < length && index < length)
                    {
                        writer.Write(chunkSize); // Writes the length of the transparent pixels
                        coloredPos = writer.BaseStream.Position; // Save colored position
                        writer.BaseStream.Seek(2, SeekOrigin.Current); // Skip colored position
                        chunkSize = 0;

                        while (index < length)
                        {
                            read = index * 4;

                            byte alpha = pixels[read++];
                            byte red = pixels[read++];
                            byte green = pixels[read++];
                            byte blue = pixels[read++];

                            if (alpha == 0)
                            {
                                break;
                            }

                            writer.Write(red);
                            writer.Write(green);
                            writer.Write(blue);

                            if (transparent)
                            {
                                writer.Write(alpha);
                            }

                            chunkSize++;
                            index++;
                        }

                        finishOffset = writer.BaseStream.Position;
                        writer.BaseStream.Seek(coloredPos, SeekOrigin.Begin); // Go back to chunksize indicator
                        writer.Write(chunkSize); // Writes the length of he colored pixels
                        writer.BaseStream.Seek(finishOffset, SeekOrigin.Begin);
                    }
                }

                compressedPixels = ((MemoryStream)writer.BaseStream).ToArray();
            }

            return compressedPixels;
        }
        public static byte[] UncompressPixelsBGRA(byte[] compressedPixels, bool transparent)
        {
            if (compressedPixels == null)
            {
                throw new ArgumentNullException(nameof(compressedPixels));
            }

            int read = 0;
            int write = 0;
            int pos = 0;
            int transparentPixels = 0;
            int coloredPixels = 0;
            int length = compressedPixels.Length;
            byte bitPerPixel = (byte)(transparent ? 4 : 3);
            byte[] pixels = new byte[ARGBPixelsDataSize];

            for (read = 0; read < length; read += 4 + (bitPerPixel * coloredPixels))
            {
                transparentPixels = compressedPixels[pos++] | compressedPixels[pos++] << 8;
                coloredPixels = compressedPixels[pos++] | compressedPixels[pos++] << 8;

                for (int i = 0; i < transparentPixels; i++)
                {
                    pixels[write++] = 0x00; // Blue
                    pixels[write++] = 0x00; // Green
                    pixels[write++] = 0x00; // Red
                    pixels[write++] = 0x00; // Alpha
                }

                for (int i = 0; i < coloredPixels; i++)
                {
                    byte red = compressedPixels[pos++];
                    byte green = compressedPixels[pos++];
                    byte blue = compressedPixels[pos++];
                    byte alpha = transparent ? compressedPixels[pos++] : (byte)0xFF;

                    pixels[write++] = blue;
                    pixels[write++] = green;
                    pixels[write++] = red;
                    pixels[write++] = alpha;
                }
            }

            // Fills the remaining pixels
            while (write < ARGBPixelsDataSize)
            {
                pixels[write++] = 0x00; // Blue
                pixels[write++] = 0x00; // Green
                pixels[write++] = 0x00; // Red
                pixels[write++] = 0x00; // Alpha
            }

            return pixels;
        }
        public static byte[] UncompressPixelsARGB(byte[] compressedPixels, bool transparent)
        {
            if (compressedPixels == null)
            {
                throw new ArgumentNullException(nameof(compressedPixels));
            }

            int read = 0;
            int write = 0;
            int pos = 0;
            int transparentPixels = 0;
            int coloredPixels = 0;
            int length = compressedPixels.Length;
            byte bitPerPixel = (byte)(transparent ? 4 : 3);
            byte[] pixels = new byte[ARGBPixelsDataSize];

            for (read = 0; read < length; read += 4 + (bitPerPixel * coloredPixels))
            {
                transparentPixels = compressedPixels[pos++] | compressedPixels[pos++] << 8;
                coloredPixels = compressedPixels[pos++] | compressedPixels[pos++] << 8;

                for (int i = 0; i < transparentPixels; i++)
                {
                    pixels[write++] = 0x00; // alpha
                    pixels[write++] = 0x00; // red
                    pixels[write++] = 0x00; // green
                    pixels[write++] = 0x00; // blue
                }

                for (int i = 0; i < coloredPixels; i++)
                {
                    byte red = compressedPixels[pos++];
                    byte green = compressedPixels[pos++];
                    byte blue = compressedPixels[pos++];
                    byte alpha = transparent ? compressedPixels[pos++] : (byte)0xFF;

                    pixels[write++] = alpha;
                    pixels[write++] = red;
                    pixels[write++] = green;
                    pixels[write++] = blue;
                }
            }

            // Fills the remaining pixels
            while (write < ARGBPixelsDataSize)
            {
                pixels[write++] = 0x00; // alpha
                pixels[write++] = 0x00; // red
                pixels[write++] = 0x00; // green
                pixels[write++] = 0x00; // blue
            }

            return pixels;
        }

        public static async Task CompileSpritesAsync(string file, SpriteStorage spriteStorage, bool transparency, uint signature, IProgress<int> progress, bool extended = true)
        {
            await Task.Run(() =>
            {
                const long MaxSprLength = (long)uint.MaxValue + 1;
                uint spriteCount = (uint)Math.Max(0, spriteStorage.SprLists.Count - 1);
                if (!extended && spriteCount > ushort.MaxValue)
                    throw new IOException($"The standard SPR format supports at most {ushort.MaxValue} sprites. This export has {spriteCount}.");

                long tablePosition = extended ? 8 : 6;
                long dataPosition = tablePosition + spriteCount * 4L;
                if (dataPosition > MaxSprLength)
                    throw new IOException("The sprite address table exceeds the SPR format's 4 GiB limit.");

                string outputPath = Path.GetFullPath(file);
                string tempFile = Path.Combine(Path.GetDirectoryName(outputPath)!, Path.GetRandomFileName());
                var stream = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                try
                {
                    using (stream)
                    using (var writer = new BinaryWriter(stream))
                    {
                        writer.Write(signature);
                        if (extended)
                            writer.Write(spriteCount);
                        else
                            writer.Write((ushort)spriteCount);

                        int lastProgress = 0;
                        for (uint id = 1; id <= spriteCount; id++)
                        {
                            using var bitmap = new Bitmap(spriteStorage.getSpriteStream(id));
                            byte[] data = CompressBitmap(bitmap, transparency);

                            stream.Seek(tablePosition, SeekOrigin.Begin);
                            if (data.Length == 0)
                            {
                                writer.Write(0u);
                            }
                            else
                            {
                                const int SpriteHeaderSize = 3 + sizeof(ushort);
                                if (dataPosition + SpriteHeaderSize + data.Length > MaxSprLength)
                                    throw new IOException($"The export exceeds the SPR format's 4 GiB limit at sprite {id}.");

                                writer.Write((uint)dataPosition);
                                stream.Seek(dataPosition, SeekOrigin.Begin);
                                writer.Write((byte)0xFF);
                                writer.Write((byte)0x00);
                                writer.Write((byte)0xFF);
                                writer.Write((ushort)data.Length);
                                writer.Write(data);
                                dataPosition = stream.Position;
                            }

                            tablePosition += sizeof(uint);
                            int percentage = (int)(id * 100L / spriteCount);
                            if (percentage > lastProgress)
                            {
                                progress?.Report(percentage);
                                lastProgress = percentage;
                            }
                        }
                    }

                    File.Move(tempFile, outputPath, overwrite: true);
                }
                catch
                {
                    try
                    {
                        File.Delete(tempFile);
                    }
                    catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
                    {
                        // Preserve the original export error.
                    }

                    throw;
                }
            });
        }
    }

    public class SpriteStorage
    {
        public string SprPath { get; set; }
        public uint Signature;
        public bool Transparency;
        public IProgress<int>? ProgressListener { get; set; }
        public Dictionary<uint, Sprite> Sprites { get; set; }
        public ConcurrentDictionary<int, MemoryStream> SprLists { get; set; }

        public SpriteStorage()
        {
            Sprites = new Dictionary<uint, Sprite>();
            SprLists = new ConcurrentDictionary<int, MemoryStream>();
            Transparency = false;
            Sprite blankSpr = new Sprite
            {
                ID = 0,
                CompressedPixels = Array.Empty<byte>(),
            };
            using Bitmap _bmp = blankSpr.GetBitmap();
            _bmp.Save(blankSpr.MemoryStream, ImageFormat.Png);
            blankSpr.CompressedPixels = null;
            Sprites[0] = blankSpr;
            SprLists[0] = blankSpr.MemoryStream;
        }
        public SpriteStorage(string path, bool transparency, IProgress<int>? progressListener = null)
        {
            SprPath = path;
            Sprites = [];
            SprLists = [];
            Transparency = transparency;
            ProgressListener = progressListener;
        }
        public void LoadSprites() {
            Sprite.CreateBlankSprite();
            using FileStream fileStream = new(SprPath, FileMode.Open, FileAccess.Read);
            using BinaryReader reader = new(fileStream);

            Signature = reader.ReadUInt32();

            bool isExtended = MainWindow.GetCurrentPreset()?.Extended ?? false;
            uint totalPics = isExtended ? reader.ReadUInt32() : reader.ReadUInt16();

            List<(uint Index, uint Id)> spriteIndexes = new(Convert.ToInt32(totalPics));
            Sprite blankSpr = new() {
                ID = 0,
                CompressedPixels = [],
            };
            using Bitmap _bmp = blankSpr.GetBitmap();
            _bmp.Save(blankSpr.MemoryStream, ImageFormat.Png);
            blankSpr.CompressedPixels = null;
            Sprites[0] = blankSpr;
            SprLists[0] = blankSpr.MemoryStream;
            int lastReportedProgress = -1;
            for (uint i = 0; i < totalPics; ++i) {
                Sprite sprite = new() {
                    ID = i + 1,
                    Transparent = Transparency
                };
                Sprites[sprite.ID] = sprite;
                SprLists[(int)sprite.ID] = sprite.MemoryStream;
                int progress = (int)(i * 100 / totalPics);
                if (progress != lastReportedProgress && ProgressListener != null) {
                    ProgressListener.Report(progress);
                    lastReportedProgress = progress;
                }
            }
        }

        private readonly object[] spriteLoadLocks = Array.ConvertAll(new int[16], _ => new object());

        public MemoryStream getSpriteStream(uint id)
        {
            var cached = SprLists[(int)id];
            if (cached != null && cached.Length > 0)
                return cached;

            lock (spriteLoadLocks[id % spriteLoadLocks.Length])
                return LoadSpriteStream(id);
        }

        private MemoryStream LoadSpriteStream(uint id)
        {
            if (SprLists[(int)id] != null && SprLists[(int)id].Length > 0)
            {
                return SprLists[(int)id];
            }

            bool isExtended = MainWindow.GetCurrentPreset()?.Extended ?? false;

            MemoryStream stream = ReadSpritePng(id, isExtended);
            Sprites[id].MemoryStream = stream;
            SprLists[(int)id] = stream;
            return stream;
        }

        internal MemoryStream ReadForCompare(uint id)
        {
            lock (spriteLoadLocks[id % spriteLoadLocks.Length])
            {
                if (!SprLists.TryGetValue((int)id, out var cached))
                    return null;
                if (cached != null && cached.Length > 0)
                    return new MemoryStream(cached.ToArray(), writable: false);
                try
                {
                    return ReadSpritePng(id, MainWindow.GetCurrentPreset()?.Extended ?? false);
                }
                catch (IOException)
                {
                    return null;
                }
            }
        }

        private MemoryStream ReadSpritePng(uint id, bool isExtended)
        {
            var sprite = new Sprite { ID = id, Transparent = Sprites[id].Transparent };
            using (FileStream fileStream = new(SprPath, FileMode.Open, FileAccess.Read))
            {
                using BinaryReader reader = new(fileStream);
                reader.BaseStream.Seek((isExtended ? 8 : 6) + (id - 1) * 4L, SeekOrigin.Begin);
                uint address = reader.ReadUInt32();
                if (address == 0)
                {
                    sprite.Size = 0;
                    sprite.CompressedPixels = [];
                }
                else
                {
                    reader.BaseStream.Seek(address + 3L, SeekOrigin.Begin);
                    sprite.Size = reader.ReadUInt16();
                    sprite.CompressedPixels = reader.ReadBytes((ushort)sprite.Size);
                }
            }

            var stream = new MemoryStream();
            using (Bitmap bmp = sprite.GetBitmap())
            {
                bmp.Save(stream, ImageFormat.Png);
            }
            return stream;
        }

    }

}
