using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor.Editor.Import
{
    /// <summary>
    /// Isolated "open another client" session. Loads into its own catalog and
    /// sprite dictionaries so the open project's <see cref="MainWindow"/> statics
    /// stay untouched.
    /// </summary>
    public sealed class ImportSession : IDisposable
    {
        private readonly object[] _sheetLocks = Array.ConvertAll(new int[16], _ => new object());
        private bool _disposed;

        private ImportSession()
        {
            SprLists = new ConcurrentDictionary<int, MemoryStream>();
            AllSprList = [];
            Catalog = [];
        }

        public Appearances Appearances { get; private set; }
        public List<ShowList> AllSprList { get; }
        public ConcurrentDictionary<int, MemoryStream> SprLists { get; private set; }
        public List<MainWindow.Catalog> Catalog { get; }
        public SpriteStorage LegacyStorage { get; private set; }
        public string ClientPath { get; private set; }
        public bool IsModern { get; private set; }

        public MemoryStream GetSpriteStream(uint id)
        {
            if (IsModern)
                return GetModernSpriteStream((int)id);

            if (LegacyStorage == null)
                return null;
            try
            {
                return LegacyStorage.getSpriteStream(id);
            }
            catch
            {
                return null;
            }
        }

        internal void ValidateSprites(IEnumerable<Appearance> appearances)
        {
            var checkedIds = new HashSet<uint>();
            foreach (var appearance in appearances)
            {
                if (appearance == null)
                    continue;
                foreach (var group in appearance.FrameGroup)
                {
                    if (group.SpriteInfo == null)
                        throw new InvalidDataException($"Appearance {appearance.Id} has incomplete frame groups.");
                    foreach (uint id in group.SpriteInfo.SpriteId)
                    {
                        if ((!IsModern && id == 0) || !checkedIds.Add(id))
                            continue;
                        if (GetSpriteStream(id) is not { Length: > 0 })
                            throw new InvalidDataException($"Appearance {appearance.Id} references missing sprite {id}.");
                    }
                }
            }
        }

        public bool HasSpriteId(uint id)
        {
            if (IsModern)
                return SprLists.ContainsKey((int)id);
            return LegacyStorage?.Sprites.ContainsKey(id) == true;
        }

        public static ImportSession Load(string folderPath, bool hostIsModern, IProgress<int> progress)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
                throw new ArgumentException("Client path is empty.", nameof(folderPath));

            string folder = folderPath;
            if (!folder.EndsWith("\\", StringComparison.Ordinal) && !folder.EndsWith("/", StringComparison.Ordinal))
                folder += "\\";

            bool hasCatalog = File.Exists(folder + "catalog-content.json");
            bool hasLegacy = File.Exists(Path.Combine(folder, "Tibia.dat")) && File.Exists(Path.Combine(folder, "Tibia.spr"));

            var session = new ImportSession { ClientPath = folder };

            if (hostIsModern)
            {
                if (!hasCatalog)
                    throw new FileNotFoundException(hasLegacy
                        ? "That folder is a legacy client (Tibia.dat / Tibia.spr) but the open project is a modern one. Import requires a matching format."
                        : "The selected folder does not contain catalog-content.json.");
                session.LoadModern(folder, progress);
            }
            else
            {
                if (!hasLegacy)
                    throw new FileNotFoundException(hasCatalog
                        ? "That folder is a modern client (catalog-content.json) but the open project is a legacy one. Import requires a matching format."
                        : "The selected folder does not contain both Tibia.dat and Tibia.spr.");
                session.LoadLegacy(folder, progress);
            }

            return session;
        }

        private void LoadModern(string folder, IProgress<int> progress)
        {
            IsModern = true;
            var settings = new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Ignore,
                MissingMemberHandling = MissingMemberHandling.Ignore,
            };
            Catalog.AddRange(JsonConvert.DeserializeObject<List<MainWindow.Catalog>>(
                File.ReadAllText(folder + "catalog-content.json"), settings) ?? []);
            if (Catalog.Count == 0)
                throw new InvalidOperationException("catalog-content.json has no entries.");

            MainWindow.Catalog appearancesEntry = Catalog.FirstOrDefault(entry =>
                string.Equals(entry.Type, "appearances", StringComparison.OrdinalIgnoreCase))
                ?? Catalog[0];
            string datPath = Path.Combine(folder, appearancesEntry.File);
            if (!File.Exists(datPath))
                throw new FileNotFoundException($"Could not find the appearances file referenced by catalog-content.json ({appearancesEntry.File}).");

            using (FileStream stream = new(datPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                Appearances = Appearances.Parser.ParseFrom(stream);

            int spriteSheets = 0;
            int loadedSheets = 0;
            foreach (MainWindow.Catalog sheet in Catalog)
            {
                if (!string.Equals(sheet.Type, "sprite", StringComparison.OrdinalIgnoreCase))
                    continue;
                spriteSheets++;
                for (int i = sheet.FirstSpriteid; i <= sheet.LastSpriteid; i++)
                    SprLists[i] = null;
            }

            int maxVal = Catalog
                .Where(entry => string.Equals(entry.Type, "sprite", StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.LastSpriteid)
                .DefaultIfEmpty(-1)
                .Max();
            if (maxVal >= 0)
            {
                for (uint i = 0; i <= (uint)maxVal; i++)
                    AllSprList.Add(new ShowList { Id = i });
            }

            progress?.Report(spriteSheets == 0 ? 100 : 0);
            foreach (MainWindow.Catalog sheet in Catalog)
            {
                if (!string.Equals(sheet.Type, "sprite", StringComparison.OrdinalIgnoreCase))
                    continue;
                loadedSheets++;
                progress?.Report(spriteSheets == 0 ? 100 : loadedSheets * 100 / spriteSheets);
            }
        }

        private void LoadLegacy(string folder, IProgress<int> progress)
        {
            IsModern = false;
            string datPath = Path.Combine(folder, "Tibia.dat");
            string sprPath = Path.Combine(folder, "Tibia.spr");

            Appearances = ReadLegacyAppearances(datPath);
            bool transparency = MainWindow.GetCurrentPreset()?.Transparent == true;
            LegacyStorage = new SpriteStorage(sprPath, transparency, progress);
            LegacyStorage.LoadSprites();
            SprLists = LegacyStorage.SprLists;
            uint count = LegacyStorage.Sprites.Count == 0 ? 0 : LegacyStorage.Sprites.Keys.Max() + 1;
            for (uint i = 0; i < count; i++)
                AllSprList.Add(new ShowList { Id = i });
        }

        private static Appearances ReadLegacyAppearances(string datPath)
        {
            int hostVersion = MainWindow.GetCurrentLoadedVersion();
            try
            {
                var dat = new LegacyAppearance();
                dat.ReadLegacyDat(datPath, hostVersion);
                return dat.Appearances;
            }
            catch (Exception ex)
            {
                throw new InvalidDataException(
                    "Could not read Tibia.dat with the open project's client version. Import requires a matching legacy format.",
                    ex);
            }
        }

        private MemoryStream GetModernSpriteStream(int spriteId)
        {
            if (SprLists.TryGetValue(spriteId, out MemoryStream cached) && cached != null)
                return cached;

            MainWindow.Catalog sheet = Catalog.FirstOrDefault(entry =>
                string.Equals(entry.Type, "sprite", StringComparison.OrdinalIgnoreCase) &&
                entry.FirstSpriteid <= spriteId && entry.LastSpriteid >= spriteId);
            if (sheet == null)
                return null;

            lock (_sheetLocks[(uint)spriteId % (uint)_sheetLocks.Length])
            {
                if (SprLists.TryGetValue(spriteId, out cached) && cached != null)
                    return cached;

                lock (sheet)
                {
                    if (SprLists.TryGetValue(spriteId, out cached) && cached != null)
                        return cached;
                    try
                    {
                        using Bitmap atlas = sheet.LoadSpriteSheet(ClientPath);
                        SliceSheet(atlas, sheet);
                    }
                    catch
                    {
                        return null;
                    }
                }
            }

            return SprLists.TryGetValue(spriteId, out cached) ? cached : null;
        }

        private void SliceSheet(Bitmap bitmap, MainWindow.Catalog sheet)
        {
            if (sheet.SpriteType < 0)
                throw new InvalidDataException($"Sprite sheet {sheet.File} has no sprite type.");

            using Bitmap tileSetImage = new(bitmap);
            int tileCount = sheet.LastSpriteid - sheet.FirstSpriteid;
            int sprCount = 0;
            var layout = DatEditor.GetSpriteLayout(sheet.SpriteType);
            var tileSize = new System.Drawing.Size(layout.SpriteSizeX, layout.SpriteSizeY);

            for (int row = 0; row < layout.Rows; row++)
            {
                for (int col = 0; col < layout.Cols; col++)
                {
                    if (sprCount > tileCount)
                        return;

                    using var tile = new Bitmap(tileSize.Width, tileSize.Height, tileSetImage.PixelFormat);
                    using (Graphics graphics = Graphics.FromImage(tile))
                    {
                        var source = new Rectangle(col * tileSize.Width, row * tileSize.Height, tileSize.Width, tileSize.Height);
                        graphics.DrawImage(tileSetImage, new Rectangle(0, 0, tileSize.Width, tileSize.Height), source, GraphicsUnit.Pixel);
                    }

                    var stream = new MemoryStream();
                    tile.Save(stream, ImageFormat.Png);
                    stream.Position = 0;
                    SprLists[sheet.FirstSpriteid + sprCount] = stream;
                    sprCount++;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            SprLists.Clear();
            AllSprList.Clear();
            Catalog.Clear();
            LegacyStorage = null;
            Appearances = null;
        }
    }
}
