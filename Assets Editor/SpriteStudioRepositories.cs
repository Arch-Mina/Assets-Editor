using Assets_Editor.Editor.Helpers;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Assets_Editor
{
    public interface ISpriteRepository
    {
        byte SpriteSize { get; }
        BitmapSource GetSprite(uint id);
        SpriteEditResult ReplaceSprite(uint id, BitmapSource image);
        SpriteEditResult AddSprite(BitmapSource image);
        IReadOnlyList<SpriteEditResult> AddSprites(IReadOnlyList<BitmapSource> images);
        SpriteEditResult DeleteSprite(uint id);
        IReadOnlyList<SpriteSheetInfo> GetSheets();
        SpriteSheet LoadSheet(SpriteSheetInfo sheet);
        SpriteEditResult CreateSheet(int tileWidth, int tileHeight);
    }

    public static class SpriteRepositoryFactory
    {
        public static ISpriteRepository Create(DatEditor editor)
        {
            if (editor == null) throw new ArgumentNullException(nameof(editor));
            return editor.IsModern
                ? new ModernSpriteRepository(editor)
                : new LegacySpriteRepository(editor);
        }
    }

    public abstract class SpriteRepositoryBase : ISpriteRepository
    {
        protected static readonly System.Drawing.Color SheetEmpty = System.Drawing.Color.FromArgb(0, 255, 0, 255);

        protected SpriteRepositoryBase(DatEditor editor)
        {
            Editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        protected DatEditor Editor { get; }
        public virtual byte SpriteSize => Sprite.DefaultSize;

        public abstract BitmapSource GetSprite(uint id);

        public virtual SpriteEditResult ReplaceSprite(uint id, BitmapSource image) =>
            SpriteEditResult.Fail("Replacing sprites is not implemented for this repository yet.");

        public virtual SpriteEditResult AddSprite(BitmapSource image) =>
            SpriteEditResult.Fail("Adding sprites is not implemented for this repository yet.");

        public virtual IReadOnlyList<SpriteEditResult> AddSprites(IReadOnlyList<BitmapSource> images) =>
            images == null ? Array.Empty<SpriteEditResult>() : images.Select(AddSprite).ToList();

        public virtual SpriteEditResult DeleteSprite(uint id) =>
            SpriteEditResult.Fail("Deleting sprites is not implemented for this repository yet.");

        public virtual IReadOnlyList<SpriteSheetInfo> GetSheets() => Array.Empty<SpriteSheetInfo>();

        public virtual SpriteSheet LoadSheet(SpriteSheetInfo sheet) =>
            new SpriteSheet { Info = sheet };

        public virtual SpriteEditResult CreateSheet(int tileWidth, int tileHeight) =>
            SpriteEditResult.Fail("Creating sprite sheets is not implemented for this repository yet.");

        protected static BitmapImage StreamToBitmap(MemoryStream stream)
        {
            if (stream == null || !stream.CanRead || stream.Length == 0)
                return null;

            using var copy = new MemoryStream(stream.ToArray(), writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = copy;
            image.EndInit();
            image.Freeze();
            return image;
        }

        protected static MemoryStream BitmapSourceToPngStream(BitmapSource source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));

            var stream = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            encoder.Save(stream);
            stream.Position = 0;
            return stream;
        }

        protected static Bitmap BitmapSourceToBitmap(BitmapSource source, int width, int height)
        {
            using Bitmap sourceBitmap = BitmapSourceToBitmapPreserveAlpha(source);
            var target = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);

            using (Graphics graphics = Graphics.FromImage(target))
            {
                graphics.Clear(System.Drawing.Color.Transparent);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                graphics.DrawImage(sourceBitmap, new System.Drawing.Rectangle(0, 0, width, height));
            }

            return target;
        }

        protected static BitmapImage BitmapToPngBitmapImage(Bitmap bitmap)
        {
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            stream.Position = 0;
            return StreamToBitmap(stream);
        }

        protected static Bitmap BitmapSourceToBitmapPreserveAlpha(BitmapSource source)
        {
            BitmapSource formatted = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

            int width = formatted.PixelWidth;
            int height = formatted.PixelHeight;
            int stride = width * 4;
            byte[] pixels = new byte[height * stride];
            formatted.CopyPixels(pixels, stride, 0);

            var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            BitmapData data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            return bitmap;
        }

        protected static void BlitSpriteOntoSheet(Bitmap atlas, Bitmap sprite, int x, int y, int width, int height)
        {
            using Graphics graphics = Graphics.FromImage(atlas);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            using (var brush = new SolidBrush(SheetEmpty))
                graphics.FillRectangle(brush, x, y, width, height);
            graphics.CompositingMode = CompositingMode.SourceOver;
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(sprite, new System.Drawing.Rectangle(x, y, width, height));
        }

        protected static void UpdateShowListImage(uint id, BitmapSource image)
        {
            ShowList item = MainWindow.AllSprList.FirstOrDefault(sprite => sprite.Id == id);
            if (item != null)
                item.Image = image;
        }

        protected static void AddShowListItem(uint id, BitmapSource image = null)
        {
            if (MainWindow.AllSprList.Any(sprite => sprite.Id == id))
                return;

            MainWindow.AllSprList.Add(new ShowList { Id = id, Image = image });
        }

        protected static BitmapSource CreateBlankBitmapSource(int width, int height)
        {
            using var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            return BitmapToPngBitmapImage(bitmap);
        }

        protected static BitmapSource NormalizeToSupportedTile(BitmapSource image)
        {
            if (DatEditor.SpriteSizes.Any(size => size.Width == image.PixelWidth && size.Height == image.PixelHeight))
                return image;

            using Bitmap normalized = BitmapSourceToBitmap(image, Sprite.DefaultSize, Sprite.DefaultSize);
            return BitmapToPngBitmapImage(normalized);
        }
    }

    public sealed class LegacySpriteRepository : SpriteRepositoryBase
    {
        public LegacySpriteRepository(DatEditor editor) : base(editor) { }

        public override BitmapSource GetSprite(uint id)
        {
            try
            {
                if (MainWindow.MainSprStorage == null)
                    return null;
                return StreamToBitmap(MainWindow.MainSprStorage.getSpriteStream(id));
            }
            catch
            {
                return null;
            }
        }

        public override SpriteEditResult ReplaceSprite(uint id, BitmapSource image)
        {
            if (image == null)
                return SpriteEditResult.Fail("No sprite image was provided.");
            if (id == 0)
                return SpriteEditResult.Fail("Sprite 0 cannot be replaced.");
            if (MainWindow.MainSprStorage == null)
                return SpriteEditResult.Fail("Legacy sprite storage is not loaded.");
            if (!MainWindow.SprLists.ContainsKey((int)id))
                return SpriteEditResult.Fail($"Sprite {id} is missing from the project.");

            using var edit = Editor.JoinOrBeginProjectEdit("replace sprite", objects: false);
            using Bitmap bitmap = BitmapSourceToBitmap(image, SpriteSize, SpriteSize);
            BitmapImage normalizedImage = BitmapToPngBitmapImage(bitmap);
            MemoryStream stream = BitmapSourceToPngStream(normalizedImage);

            Editor.SetSprite((int)id, stream);
            StoreLegacySprite(id, stream);
            UpdateShowListImage(id, normalizedImage);
            Editor.RefreshSpriteStudioViews();
            return SpriteEditResult.Ok($"Replaced legacy sprite {id}.", id);
        }

        public override SpriteEditResult AddSprite(BitmapSource image)
        {
            var results = AddSprites(image == null ? Array.Empty<BitmapSource>() : new[] { image });
            return results.FirstOrDefault() ?? SpriteEditResult.Fail("No sprite image was provided.");
        }

        public override IReadOnlyList<SpriteEditResult> AddSprites(IReadOnlyList<BitmapSource> images)
        {
            if (images == null || images.Count == 0)
                return Array.Empty<SpriteEditResult>();
            if (MainWindow.MainSprStorage == null)
                return new[] { SpriteEditResult.Fail("Legacy sprite storage is not loaded.") };

            using var edit = Editor.JoinOrBeginProjectEdit("import studio sprites", objects: false);
            var results = new List<SpriteEditResult>();
            foreach (BitmapSource image in images.Where(item => item != null))
            {
                uint id = (uint)MainWindow.SprLists.Count;
                using Bitmap bitmap = BitmapSourceToBitmap(image, SpriteSize, SpriteSize);
                BitmapImage normalizedImage = BitmapToPngBitmapImage(bitmap);
                MemoryStream stream = BitmapSourceToPngStream(normalizedImage);
                Editor.SetSprite((int)id, stream);
                StoreLegacySprite(id, stream);
                AddShowListItem(id, normalizedImage);
                results.Add(SpriteEditResult.Ok($"Imported legacy sprite {id}.", id));
            }

            Editor.RefreshSpriteStudioViews();
            return results;
        }

        public override SpriteEditResult DeleteSprite(uint id)
        {
            if (id == 0)
                return SpriteEditResult.Fail("Sprite 0 cannot be cleared.");
            return ReplaceSprite(id, CreateBlankBitmapSource(SpriteSize, SpriteSize));
        }

        private static void StoreLegacySprite(uint id, MemoryStream stream)
        {
            MainWindow.MainSprStorage.SprLists[(int)id] = stream;
            MainWindow.MainSprStorage.Sprites[id] = new Sprite
            {
                ID = id,
                Transparent = MainWindow.MainSprStorage.Transparency,
                MemoryStream = stream,
            };
        }
    }

    public sealed class ModernSpriteRepository : SpriteRepositoryBase
    {
        public ModernSpriteRepository(DatEditor editor) : base(editor) { }

        public override BitmapSource GetSprite(uint id)
        {
            try
            {
                if (MainWindow.SprLists == null)
                    return null;
                if (!MainWindow.SprLists.ContainsKey((int)id))
                    return null;
                return StreamToBitmap(MainWindow.getSpriteStream((int)id));
            }
            catch
            {
                return null;
            }
        }

        public override IReadOnlyList<SpriteSheetInfo> GetSheets()
        {
            if (MainWindow.catalog == null)
                return Array.Empty<SpriteSheetInfo>();

            return MainWindow.catalog
                .Where(sheet => string.Equals(sheet.Type, "sprite", StringComparison.OrdinalIgnoreCase))
                .Select(sheet =>
                {
                    ModernSheetSpriteType.TryGetTileSize(sheet, out int tileWidth, out int tileHeight);
                    int lastSpriteId = sheet.LastSpriteid;
                    if (tileWidth > 0 && tileHeight > 0)
                    {
                        var layout = DatEditor.GetSpriteLayout(sheet.SpriteType);
                        int capacity = layout.Cols * layout.Rows;
                        if (capacity > 0)
                            lastSpriteId = Math.Min(sheet.LastSpriteid, sheet.FirstSpriteid + capacity - 1);
                    }

                    return new SpriteSheetInfo
                    {
                        Name = string.IsNullOrWhiteSpace(sheet.File) ? $"Sprites {sheet.FirstSpriteid}-{sheet.LastSpriteid}" : sheet.File,
                        FilePath = sheet.File,
                        FirstSpriteId = sheet.FirstSpriteid,
                        LastSpriteId = lastSpriteId,
                        TileWidth = tileWidth,
                        TileHeight = tileHeight,
                        SpriteType = sheet.SpriteType,
                    };
                })
                .ToList();
        }

        public override SpriteSheet LoadSheet(SpriteSheetInfo sheet)
        {
            if (sheet == null)
                return new SpriteSheet();

            var tiles = new List<BitmapSource>();
            for (int id = sheet.FirstSpriteId; id <= sheet.LastSpriteId; id++)
                tiles.Add(GetSprite((uint)id));

            return new SpriteSheet { Info = sheet, Tiles = tiles };
        }

        public override SpriteEditResult ReplaceSprite(uint id, BitmapSource image)
        {
            if (image == null)
                return SpriteEditResult.Fail("No sprite image was provided.");

            if (id == 0)
                return SpriteEditResult.Fail("Sprite 0 cannot be replaced.");
            if (!MainWindow.SprLists.ContainsKey((int)id))
                return SpriteEditResult.Fail($"Sprite {id} is missing from the project.");

            MainWindow.Catalog sheet = Editor.GetSheetData(id);
            if (sheet == null)
                return SpriteEditResult.Fail($"No modern sprite sheet owns sprite {id}.");
            if (!ModernSheetSpriteType.TryGetTileSize(sheet, out int tileWidth, out int tileHeight))
                return SpriteEditResult.Fail("The owning sprite sheet has an unsupported tile size.");

            var layout = DatEditor.GetSpriteLayout(sheet.SpriteType);
            int index = (int)id - sheet.FirstSpriteid;
            if (index < 0 || index >= layout.Cols * layout.Rows)
                return SpriteEditResult.Fail($"Sprite {id} is outside the owning sheet atlas.");

            using var edit = Editor.JoinOrBeginProjectEdit("replace sprite", objects: false);
            Editor.TrackSheet(sheet);
            using Bitmap atlas = sheet.LoadSpriteSheet();
            using Bitmap replacement = BitmapSourceToBitmap(image, tileWidth, tileHeight);

            int x = (index % layout.Cols) * tileWidth;
            int y = (index / layout.Cols) * tileHeight;
            BlitSpriteOntoSheet(atlas, replacement, x, y, tileWidth, tileHeight);

            BitmapImage normalizedImage = BitmapToPngBitmapImage(replacement);
            Editor.SetSprite((int)id, BitmapSourceToPngStream(normalizedImage));
            DatEditor.StageSpriteSheet(sheet, atlas);
            UpdateShowListImage(id, normalizedImage);
            Editor.RefreshSpriteStudioViews();
            return SpriteEditResult.Ok($"Replaced modern sprite {id}.", id);
        }

        public override SpriteEditResult AddSprite(BitmapSource image)
        {
            if (image == null)
                return SpriteEditResult.Fail("No sprite image was provided.");
            return AddSprites(new[] { image }).FirstOrDefault()
                ?? SpriteEditResult.Fail("No sprite was imported.");
        }

        public override IReadOnlyList<SpriteEditResult> AddSprites(IReadOnlyList<BitmapSource> images)
        {
            if (images == null || images.Count == 0)
                return Array.Empty<SpriteEditResult>();

            var streams = new List<MemoryStream>();
            foreach (BitmapSource image in images)
            {
                if (image == null)
                    continue;
                streams.Add(BitmapSourceToPngStream(NormalizeToSupportedTile(image)));
            }

            if (streams.Count == 0)
                return Array.Empty<SpriteEditResult>();

            IReadOnlyList<uint> ids = Editor.ImportStudioSprites(streams);
            var results = new List<SpriteEditResult>();
            for (int i = 0; i < ids.Count; i++)
                results.Add(SpriteEditResult.Ok($"Imported modern sprite {ids[i]}.", ids[i]));
            return results;
        }

        public override SpriteEditResult CreateSheet(int tileWidth, int tileHeight)
        {
            if (!ModernSheetSpriteType.TryGetIndex(tileWidth, tileHeight, out int spriteType))
                return SpriteEditResult.Fail($"Unsupported sheet tile size {tileWidth}x{tileHeight}.");

            var layout = DatEditor.GetSpriteLayout(spriteType);
            int capacity = layout.Cols * layout.Rows;
            uint firstId = (uint)MainWindow.AllSprList.Count;

            using var edit = Editor.JoinOrBeginProjectEdit("create sprite sheet", objects: false);
            using var atlas = new Bitmap(DatEditor.SprSheetWidth, DatEditor.SprSheetHeight, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(atlas))
                graphics.Clear(SheetEmpty);

            BitmapSource blank = CreateBlankBitmapSource(tileWidth, tileHeight);
            for (int i = 0; i < capacity; i++)
            {
                uint id = firstId + (uint)i;
                Editor.SetSprite((int)id, null);
                AddShowListItem(id, blank);
            }

            var catalogEntry = new MainWindow.Catalog
            {
                Type = "sprite",
                SpriteType = spriteType,
                FirstSpriteid = (int)firstId,
                LastSpriteid = (int)(firstId + (uint)capacity - 1),
                Area = 0,
            };
            DatEditor.StageSpriteSheet(catalogEntry, atlas);
            MainWindow.catalog.Add(catalogEntry);
            Editor.RefreshSpriteStudioViews();
            return SpriteEditResult.Ok($"Created sheet {firstId}-{catalogEntry.LastSpriteid} ({tileWidth}x{tileHeight}).", firstId);
        }

        public override SpriteEditResult DeleteSprite(uint id)
        {
            MainWindow.Catalog sheet = Editor.GetSheetData(id);
            if (sheet == null)
                return SpriteEditResult.Fail($"No modern sprite sheet owns sprite {id}.");
            if (!ModernSheetSpriteType.TryGetTileSize(sheet, out int tileWidth, out int tileHeight))
                return SpriteEditResult.Fail("The owning sprite sheet has an unsupported tile size.");
            return ReplaceSprite(id, CreateBlankBitmapSource(tileWidth, tileHeight));
        }
    }
}
