using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor.Editor.Import
{
    /// <summary>
    /// Sprite-payload equality for Compare. Modern clients hash sheet files first
    /// and decode pixels only when ids or sheet bytes differ.
    /// </summary>
    internal abstract class AppearanceSpriteComparer
    {
        public abstract bool SpritesEqual(Appearance imported, Appearance host);

        public static AppearanceSpriteComparer Create(
            Appearances main,
            Func<int, MemoryStream> mainFetch,
            ImportSession import,
            CompareProgress progress)
        {
            return import.IsModern
                ? ModernSpriteComparer.CreateModern(main, import, progress)
                : LegacySpriteComparer.CreateLegacy(main, mainFetch, import, progress);
        }

        public static long WorkUnits(Appearances main, ImportSession import)
        {
            if (import.IsModern)
            {
                return SheetSpriteHasher.CountSheets(import.Catalog) +
                       SheetSpriteHasher.CountSheets(MainWindow.catalog);
            }

            return CollectSpriteIds(import.Appearances).Count + CollectSpriteIds(main).Count;
        }

        protected static bool HashesEqual(byte[] left, byte[] right)
        {
            if (left == null && right == null)
                return true;
            if (left == null || right == null)
                return false;
            return left.AsSpan().SequenceEqual(right);
        }

        protected static byte[] ComputeAppearanceHash(Appearance appearance, Func<int, byte[]> spriteHash)
        {
            if (appearance?.FrameGroup == null || appearance.FrameGroup.Count == 0)
                return null;

            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            Span<byte> countBytes = stackalloc byte[4];
            foreach (var group in appearance.FrameGroup)
            {
                var info = group.SpriteInfo;
                if (info == null)
                    continue;

                BitConverter.TryWriteBytes(countBytes, info.SpriteId.Count);
                md5.AppendData(countBytes);
                foreach (uint spriteId in info.SpriteId)
                {
                    byte[] hash = spriteHash((int)spriteId);
                    if (hash == null)
                        md5.AppendData([0xFE]);
                    else
                        md5.AppendData(hash);
                }
            }
            return md5.GetHashAndReset();
        }

        protected static HashSet<int> CollectSpriteIds(Appearances appearances)
        {
            var ids = new HashSet<int>();
            if (appearances == null)
                return ids;

            for (int menu = 0; menu < AppearanceLanes.Count; menu++)
            {
                var lane = AppearanceLanes.Lane(appearances, menu);
                if (lane == null)
                    continue;
                foreach (var appearance in lane)
                {
                    if (appearance?.FrameGroup == null || appearance.FrameGroup.Count == 0)
                        continue;
                    foreach (var group in appearance.FrameGroup)
                    {
                        var info = group.SpriteInfo;
                        if (info == null)
                            continue;
                        foreach (uint spriteId in info.SpriteId)
                            ids.Add((int)spriteId);
                    }
                }
            }
            return ids;
        }

        private sealed class LegacySpriteComparer : AppearanceSpriteComparer
        {
            private readonly SpriteHashCache _importCache;
            private readonly SpriteHashCache _hostCache;

            private LegacySpriteComparer(SpriteHashCache importCache, SpriteHashCache hostCache)
            {
                _importCache = importCache;
                _hostCache = hostCache;
            }

            public static LegacySpriteComparer CreateLegacy(
                Appearances main,
                Func<int, MemoryStream> mainFetch,
                ImportSession import,
                CompareProgress progress)
            {
                var importCache = new SpriteHashCache(id => import.LegacyStorage.ReadForCompare((uint)id));
                var hostCache = new SpriteHashCache(id =>
                {
                    var stream = mainFetch(id);
                    return stream == null ? null : new MemoryStream(stream.ToArray(), writable: false);
                });
                Warm(importCache, CollectSpriteIds(import.Appearances), progress);
                Warm(hostCache, CollectSpriteIds(main), progress);
                return new LegacySpriteComparer(importCache, hostCache);
            }

            public override bool SpritesEqual(Appearance imported, Appearance host)
            {
                if (HashesEqual(
                    ComputeAppearanceHash(imported, _importCache.StreamHash),
                    ComputeAppearanceHash(host, _hostCache.StreamHash)))
                    return true;

                return HashesEqual(
                    ComputeAppearanceHash(imported, _importCache.PixelHash),
                    ComputeAppearanceHash(host, _hostCache.PixelHash));
            }

            private static void Warm(SpriteHashCache cache, HashSet<int> spriteIds, CompareProgress progress)
            {
                Parallel.ForEach(spriteIds, spriteId =>
                {
                    cache.StreamHash(spriteId);
                    progress.Tick();
                });
            }

        }

        private sealed class ModernSpriteComparer : AppearanceSpriteComparer
        {
            private readonly ConcurrentDictionary<int, byte[]> _importSheetKeys;
            private readonly ConcurrentDictionary<int, byte[]> _hostSheetKeys;
            private readonly Dictionary<int, MainWindow.Catalog> _importSheets;
            private readonly Dictionary<int, MainWindow.Catalog> _hostSheets;
            private readonly ConcurrentDictionary<int, byte[]> _importPixelHashes;
            private readonly ConcurrentDictionary<int, byte[]> _hostPixelHashes;
            private readonly string _importPath;

            private ModernSpriteComparer(
                ConcurrentDictionary<int, byte[]> importSheetKeys,
                ConcurrentDictionary<int, byte[]> hostSheetKeys,
                Dictionary<int, MainWindow.Catalog> importSheets,
                Dictionary<int, MainWindow.Catalog> hostSheets,
                ConcurrentDictionary<int, byte[]> importPixelHashes,
                ConcurrentDictionary<int, byte[]> hostPixelHashes,
                string importPath)
            {
                _importSheetKeys = importSheetKeys;
                _hostSheetKeys = hostSheetKeys;
                _importSheets = importSheets;
                _hostSheets = hostSheets;
                _importPixelHashes = importPixelHashes;
                _hostPixelHashes = hostPixelHashes;
                _importPath = importPath;
            }

            public static ModernSpriteComparer CreateModern(
                Appearances main,
                ImportSession import,
                CompareProgress progress)
            {
                ConcurrentDictionary<int, byte[]> importSheetKeys = null;
                ConcurrentDictionary<int, byte[]> hostSheetKeys = null;
                Parallel.Invoke(
                    () => importSheetKeys = SheetSpriteHasher.IndexSheetFiles(import.Catalog, import.ClientPath, progress.Tick),
                    () => hostSheetKeys = SheetSpriteHasher.IndexSheetFiles(MainWindow.catalog, MainWindow._assetsPath, progress.Tick));

                var importSheets = SheetSpriteHasher.MapSpriteSheets(import.Catalog);
                var hostSheets = SheetSpriteHasher.MapSpriteSheets(MainWindow.catalog);
                var importPixelHashes = new ConcurrentDictionary<int, byte[]>();
                var hostPixelHashes = new ConcurrentDictionary<int, byte[]>();
                WarmFallbackSheets(
                    main, import, importSheetKeys, hostSheetKeys,
                    importSheets, hostSheets, importPixelHashes, hostPixelHashes, progress);

                return new ModernSpriteComparer(
                    importSheetKeys, hostSheetKeys,
                    importSheets, hostSheets,
                    importPixelHashes, hostPixelHashes,
                    import.ClientPath);
            }

            public override bool SpritesEqual(Appearance imported, Appearance host)
            {
                if (SheetIdentityMatch(imported, host))
                    return true;

                return HashesEqual(
                    ComputeAppearanceHash(imported, ImportPixelHash),
                    ComputeAppearanceHash(host, HostPixelHash));
            }

            private bool SheetIdentityMatch(Appearance imported, Appearance host)
            {
                if (imported?.FrameGroup == null || host?.FrameGroup == null)
                    return imported?.FrameGroup == host?.FrameGroup;
                if (imported.FrameGroup.Count != host.FrameGroup.Count)
                    return false;

                for (int i = 0; i < imported.FrameGroup.Count; i++)
                {
                    var importInfo = imported.FrameGroup[i].SpriteInfo;
                    var hostInfo = host.FrameGroup[i].SpriteInfo;
                    if (importInfo == null || hostInfo == null)
                        return importInfo == hostInfo;
                    if (importInfo.SpriteId.Count != hostInfo.SpriteId.Count)
                        return false;

                    for (int s = 0; s < importInfo.SpriteId.Count; s++)
                    {
                        int importId = (int)importInfo.SpriteId[s];
                        int hostId = (int)hostInfo.SpriteId[s];
                        if (importId != hostId)
                            return false;
                        if (!HashesEqual(Lookup(_importSheetKeys, importId), Lookup(_hostSheetKeys, hostId)))
                            return false;
                    }
                }
                return true;
            }

            private byte[] ImportPixelHash(int spriteId) =>
                PixelHash(spriteId, _importSheets, _importPath, _importPixelHashes);

            private byte[] HostPixelHash(int spriteId) =>
                PixelHash(spriteId, _hostSheets, MainWindow._assetsPath, _hostPixelHashes);

            private static byte[] PixelHash(
                int spriteId,
                Dictionary<int, MainWindow.Catalog> sheets,
                string assetsPath,
                ConcurrentDictionary<int, byte[]> hashes)
            {
                if (hashes.TryGetValue(spriteId, out byte[] cached))
                    return cached;
                if (!sheets.TryGetValue(spriteId, out MainWindow.Catalog sheet))
                    return null;
                SheetSpriteHasher.HashSheet(sheet, assetsPath, hashes, null);
                return Lookup(hashes, spriteId);
            }

            private static void WarmFallbackSheets(
                Appearances main,
                ImportSession import,
                ConcurrentDictionary<int, byte[]> importSheetKeys,
                ConcurrentDictionary<int, byte[]> hostSheetKeys,
                Dictionary<int, MainWindow.Catalog> importSheets,
                Dictionary<int, MainWindow.Catalog> hostSheets,
                ConcurrentDictionary<int, byte[]> importPixelHashes,
                ConcurrentDictionary<int, byte[]> hostPixelHashes,
                CompareProgress progress)
            {
                var comparer = new ModernSpriteComparer(
                    importSheetKeys, hostSheetKeys,
                    importSheets, hostSheets,
                    importPixelHashes, hostPixelHashes,
                    import.ClientPath);
                var importFallback = new HashSet<MainWindow.Catalog>();
                var hostFallback = new HashSet<MainWindow.Catalog>();

                for (int menu = 0; menu < AppearanceLanes.Count; menu++)
                {
                    var importLane = AppearanceLanes.Lane(import.Appearances, menu);
                    var mainLane = AppearanceLanes.Lane(main, menu);
                    if (importLane == null || mainLane == null)
                        continue;

                    var mainById = new Dictionary<uint, Appearance>();
                    foreach (var appearance in mainLane)
                    {
                        if (appearance?.FrameGroup != null && appearance.FrameGroup.Count > 0)
                            mainById[appearance.Id] = appearance;
                    }

                    foreach (var imported in importLane)
                    {
                        if (imported?.FrameGroup == null || imported.FrameGroup.Count == 0)
                            continue;
                        if (!mainById.TryGetValue(imported.Id, out var host))
                            continue;
                        if (comparer.SheetIdentityMatch(imported, host))
                            continue;
                        CollectSheets(imported, importSheets, importFallback);
                        CollectSheets(host, hostSheets, hostFallback);
                    }
                }

                progress.AddWork(importFallback.Count + hostFallback.Count);
                // Each LZMA decoder allocates its own dictionary and decompressed atlas.
                var options = new ParallelOptions { MaxDegreeOfParallelism = 2 };
                Parallel.ForEach(importFallback, options, sheet =>
                    SheetSpriteHasher.HashSheet(sheet, import.ClientPath, importPixelHashes, progress.Tick));
                Parallel.ForEach(hostFallback, options, sheet =>
                    SheetSpriteHasher.HashSheet(sheet, MainWindow._assetsPath, hostPixelHashes, progress.Tick));
            }

            private static void CollectSheets(
                Appearance appearance,
                Dictionary<int, MainWindow.Catalog> sheets,
                HashSet<MainWindow.Catalog> destination)
            {
                foreach (var group in appearance.FrameGroup)
                {
                    var info = group.SpriteInfo;
                    if (info == null)
                        continue;
                    foreach (uint spriteId in info.SpriteId)
                    {
                        if (sheets.TryGetValue((int)spriteId, out MainWindow.Catalog sheet))
                            destination.Add(sheet);
                    }
                }
            }

            private static byte[] Lookup(ConcurrentDictionary<int, byte[]> hashes, int spriteId) =>
                hashes.TryGetValue(spriteId, out byte[] hash) ? hash : null;
        }
    }
}
