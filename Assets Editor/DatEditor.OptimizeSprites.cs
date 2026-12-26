using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Catalog = Assets_Editor.MainWindow.Catalog;

namespace Assets_Editor;

public partial class DatEditor
{
    private sealed class PackedSprites
    {
        public readonly Dictionary<uint, uint> Ids = [];
        public Dictionary<uint, uint>? TextureIds;
        public readonly ConcurrentDictionary<int, MemoryStream> Sprites = [];
        public readonly List<Catalog> Sheets = [];
    }

    private PackedSprites RebuildSprites(OptimizationState before, OptimizationOptions options, IProgress<string> progress, CancellationToken token)
    {
        bool pack = IsLegacy ? options.MergeSprites : options.RebuildSheets;
        bool clearDuplicates = !IsLegacy && options.MergeSprites && !pack;
        var result = new PackedSprites();
        if (pack && !options.MergeSprites && options.RemoveDuplicates)
            result.TextureIds = [];
        var seen = new Dictionary<string, uint>();
        if (IsLegacy)
        {
            for (int id = 0; id < before.Sprites.Count; id++)
            {
                token.ThrowIfCancellationRequested();
                if (id % 256 == 0)
                    progress.Report($"Checking sprites {id} / {before.Sprites.Count}…");
                var stream = MainWindow.MainSprStorage.getSpriteStream((uint)id);
                using var input = new MemoryStream(stream.ToArray(), writable: false);
                using var bitmap = new Bitmap(input);
                var key = SpriteKey(bitmap);
                if (!seen.TryGetValue(key, out uint target))
                {
                    target = pack ? (uint)result.Sprites.Count : (uint)id;
                    seen.Add(key, target);
                    if (pack)
                        result.Sprites[(int)target] = stream;
                }
                result.Ids.Add((uint)id, target);
            }
            return result;
        }

        var sheets = before.Catalog.Where(entry => entry.Type == "sprite").OrderBy(entry => entry.FirstSpriteid).ToArray();
        var reserved = CreateReservedSpriteSheetFileNames();
        var alpha = new Dictionary<Catalog, Dictionary<uint, byte>>();
        foreach (var change in before.Transparency)
        {
            if (!alpha.TryGetValue(change.Catalog, out var values))
                alpha.Add(change.Catalog, values = []);
            foreach (var id in change.SpriteIds)
                values[id] = change.AlphaValue;
        }

        int processed = 0;
        var batches = pack ? sheets.GroupBy(sheet => sheet.SpriteType) :
            sheets.GroupBy(sheet => sheet.FirstSpriteid);
        foreach (var batch in batches)
        {
            int spriteType = batch.First().SpriteType;
            if (spriteType < 0 || spriteType >= SpriteSizes.Count)
                throw new InvalidDataException($"Unsupported sprite type {spriteType}.");
            var layout = GetSpriteLayout(spriteType);
            int capacity = layout.Cols * layout.Rows;
            using var output = pack ? new Bitmap(SprSheetWidth, SprSheetHeight, PixelFormat.Format32bppArgb) : null;
            int width = layout.SpriteSizeX;
            int height = layout.SpriteSizeY;
            var pixels = new byte[width * height * 4];
            var destination = pack ? new byte[SprSheetWidth * SprSheetHeight * 4] : Array.Empty<byte>();
            int slot = 0;

            void FlushSheet(Catalog? original = null)
            {
                if (slot == 0 && original == null)
                    return;
                token.ThrowIfCancellationRequested();
                int first = result.Sprites.Count;
                var sheet = new Catalog
                {
                    Type = "sprite", SpriteType = spriteType, Area = original?.Area ?? 0,
                    Version = original?.Version ?? int.MinValue,
                    FirstSpriteid = original?.FirstSpriteid ?? first,
                    LastSpriteid = original?.LastSpriteid ?? first + capacity - 1
                };
                using var bitmap = original == null ? null : new Bitmap(SprSheetWidth, SprSheetHeight, PixelFormat.Format32bppArgb);
                var targetBitmap = bitmap ?? output!;
                var data = targetBitmap.LockBits(new Rectangle(0, 0, targetBitmap.Width, targetBitmap.Height),
                    ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int row = 0; row < targetBitmap.Height; row++)
                        Marshal.Copy(destination, row * targetBitmap.Width * 4, data.Scan0 + row * data.Stride, targetBitmap.Width * 4);
                }
                finally
                {
                    targetBitmap.UnlockBits(data);
                }
                StageSpriteSheet(sheet, targetBitmap, reserved);
                result.Sheets.Add(sheet);
                if (original != null)
                    return;
                for (int i = 0; i < capacity; i++)
                    result.Sprites[first + i] = null!;
                slot = 0;
                Array.Clear(destination);
            }

            foreach (var sheet in batch)
            {
                token.ThrowIfCancellationRequested();
                progress.Report($"{(pack ? "Rebuilding" : "Checking")} sprite sheets {++processed} / {sheets.Length}…");
                using var source = sheet.LoadSpriteSheet();
                if (source.Width != SprSheetWidth || source.Height != SprSheetHeight)
                    throw new InvalidDataException($"Unexpected dimensions for {sheet.File}.");
                var sourcePixels = ReadPixels(source);
                bool changed = alpha.ContainsKey(sheet);
                if (clearDuplicates)
                    destination = sourcePixels;
                if (alpha.TryGetValue(sheet, out var values))
                    foreach (var (id, value) in values)
                    {
                        int index = (int)id - sheet.FirstSpriteid;
                        if (index >= 0 && index < capacity)
                            ChangeAlphaInRegion(sourcePixels, SprSheetWidth * 4, 4,
                                new Rectangle(index % layout.Cols * width, index / layout.Cols * height, width, height), value);
                    }
                long count = (long)sheet.LastSpriteid - sheet.FirstSpriteid + 1;
                if (sheet.FirstSpriteid < 0 || count <= 0 || count > capacity)
                    throw new InvalidDataException($"Invalid sprite range in {sheet.File}.");
                for (int index = 0; index < count; index++)
                {
                    uint id = (uint)(sheet.FirstSpriteid + index);
                    int sourceOffset = (index / layout.Cols * height * SprSheetWidth + index % layout.Cols * width) * 4;
                    for (int row = 0; row < height; row++)
                        Buffer.BlockCopy(sourcePixels, sourceOffset + row * SprSheetWidth * 4, pixels, row * width * 4, width * 4);
                    uint target = pack ? (uint)(result.Sprites.Count + slot) : id;
                    if (options.MergeSprites || options.RemoveDuplicates)
                    {
                        string key = SpriteKey(pixels, width, height);
                        if (!seen.TryGetValue(key, out uint canonical))
                            seen.Add(key, canonical = target);
                        if (options.MergeSprites || !pack)
                            target = canonical;
                        else
                            result.TextureIds!.Add(id, canonical);
                    }
                    if (clearDuplicates)
                    {
                        result.Sprites[(int)id] = null!;
                        if (target != id && pixels.Any(value => value != 0))
                        {
                            changed = true;
                            for (int row = 0; row < height; row++)
                                Array.Clear(sourcePixels, sourceOffset + row * SprSheetWidth * 4, width * 4);
                        }
                    }
                    if (pack && target == result.Sprites.Count + slot)
                    {
                        int offset = (slot / layout.Cols * height * SprSheetWidth + slot % layout.Cols * width) * 4;
                        for (int row = 0; row < height; row++)
                            Buffer.BlockCopy(sourcePixels, sourceOffset + row * SprSheetWidth * 4,
                                destination, offset + row * SprSheetWidth * 4, width * 4);
                        if (++slot == capacity)
                            FlushSheet();
                    }
                    if (!result.Ids.TryAdd(id, target))
                        throw new InvalidDataException($"Overlapping sprite ranges at ID {id}.");
                }
                if (clearDuplicates)
                {
                    if (changed)
                        FlushSheet(sheet);
                    else
                        result.Sheets.Add(sheet);
                }
            }
            FlushSheet();
        }
        return result;
    }

    private static byte[] ReadPixels(Bitmap bitmap)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var pixels = new byte[bitmap.Width * bitmap.Height * 4];
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int row = 0; row < bitmap.Height; row++)
                Marshal.Copy(data.Scan0 + row * data.Stride, pixels, row * bitmap.Width * 4, bitmap.Width * 4);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return pixels;
    }

    private static string SpriteKey(Bitmap bitmap) => SpriteKey(ReadPixels(bitmap), bitmap.Width, bitmap.Height);

    private static string SpriteKey(byte[] pixels, int width, int height)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] == 0)
                pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
        }
        return $"{width}x{height}:{Convert.ToHexString(SHA256.HashData(pixels))}";
    }
}
