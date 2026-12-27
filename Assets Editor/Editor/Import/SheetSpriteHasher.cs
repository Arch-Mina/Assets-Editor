using Efundies;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace Assets_Editor.Editor.Import
{
    /// <summary>
    /// Modern sprite-sheet indexing and in-place tile hashes for Compare.
    /// </summary>
    internal static class SheetSpriteHasher
    {
        public static int CountSheets(IEnumerable<MainWindow.Catalog> catalog) =>
            SpriteSheets(catalog).Count;

        public static ConcurrentDictionary<int, byte[]> IndexSheetFiles(
            IEnumerable<MainWindow.Catalog> catalog,
            string assetsPath,
            Action tick)
        {
            var keys = new ConcurrentDictionary<int, byte[]>();
            Parallel.ForEach(SpriteSheets(catalog), sheet =>
            {
                byte[] key = HashSheetFile(sheet, assetsPath);
                if (key != null)
                {
                    for (int spriteId = sheet.FirstSpriteid; spriteId <= sheet.LastSpriteid; spriteId++)
                        keys[spriteId] = key;
                }
                tick?.Invoke();
            });
            return keys;
        }

        public static Dictionary<int, MainWindow.Catalog> MapSpriteSheets(IEnumerable<MainWindow.Catalog> catalog)
        {
            var map = new Dictionary<int, MainWindow.Catalog>();
            foreach (MainWindow.Catalog sheet in SpriteSheets(catalog))
            {
                for (int spriteId = sheet.FirstSpriteid; spriteId <= sheet.LastSpriteid; spriteId++)
                    map[spriteId] = sheet;
            }
            return map;
        }

        public static void HashSheet(
            MainWindow.Catalog sheet,
            string assetsPath,
            ConcurrentDictionary<int, byte[]> hashes,
            Action tick)
        {
            if (sheet == null)
                return;

            bool hashed = false;
            lock (sheet)
            {
                if (!hashes.ContainsKey(sheet.FirstSpriteid))
                {
                    HashSheetCore(sheet, assetsPath, hashes);
                    hashed = true;
                }
            }
            if (hashed)
                tick?.Invoke();
        }

        private static List<MainWindow.Catalog> SpriteSheets(IEnumerable<MainWindow.Catalog> catalog)
        {
            var sheets = new List<MainWindow.Catalog>();
            if (catalog == null)
                return sheets;
            foreach (MainWindow.Catalog sheet in catalog)
            {
                if (IsSpriteSheet(sheet))
                    sheets.Add(sheet);
            }
            return sheets;
        }

        private static byte[] HashSheetFile(MainWindow.Catalog sheet, string assetsPath)
        {
            try
            {
                string path = Path.Combine(assetsPath ?? string.Empty, sheet.File ?? string.Empty);
                using var stream = File.OpenRead(path);
                using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
                md5.AppendData(MD5.HashData(stream));
                Span<byte> meta = stackalloc byte[8];
                BitConverter.TryWriteBytes(meta, sheet.FirstSpriteid);
                BitConverter.TryWriteBytes(meta[4..], sheet.SpriteType);
                md5.AppendData(meta);
                return md5.GetHashAndReset();
            }
            catch
            {
                return null;
            }
        }

        private static void HashSheetCore(
            MainWindow.Catalog sheet,
            string assetsPath,
            ConcurrentDictionary<int, byte[]> hashes)
        {
            int tileCount = sheet.LastSpriteid - sheet.FirstSpriteid;
            try
            {
                using Bitmap atlas = sheet.LoadSpriteSheet(assetsPath);
                var locked = new LockBitmap(atlas);
                locked.LockBits();
                try
                {
                    var layout = DatEditor.GetSpriteLayout(sheet.SpriteType);
                    int sprCount = 0;
                    for (int row = 0; row < layout.Rows; row++)
                    {
                        for (int col = 0; col < layout.Cols; col++)
                        {
                            if (sprCount > tileCount)
                                return;

                            hashes[sheet.FirstSpriteid + sprCount] = SpritePixelHasher.HashTile(
                                locked,
                                col * layout.SpriteSizeX,
                                row * layout.SpriteSizeY,
                                layout.SpriteSizeX,
                                layout.SpriteSizeY);
                            sprCount++;
                        }
                    }
                }
                finally
                {
                    locked.UnlockBits();
                }
            }
            catch
            {
                for (int spriteId = sheet.FirstSpriteid; spriteId <= sheet.LastSpriteid; spriteId++)
                    hashes.TryAdd(spriteId, [0xFF]);
            }
        }

        private static bool IsSpriteSheet(MainWindow.Catalog sheet) =>
            sheet != null &&
            string.Equals(sheet.Type, "sprite", StringComparison.OrdinalIgnoreCase) &&
            sheet.SpriteType >= 0 &&
            sheet.LastSpriteid >= sheet.FirstSpriteid;
    }
}
