using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Assets_Editor;

public partial class DatEditor
{
    // Share decompression across both panels, including simultaneous requests for one sheet.
    private readonly Dictionary<MainWindow.Catalog, (string File, Lazy<BitmapSource> Image)> previewSheets = [];

    private static bool ScaleInView(System.Windows.Controls.ListView list) =>
        list.View == null && (RenderCapability.Tier >> 16) >= 2;

    private BitmapSource? ReadSpriteThumbnail(uint id, bool scaleInView)
    {
        if (IsLegacy || MainWindow.SprLists[(int)id] != null)
            return Utils.CreateListThumbnail(GetPreviewSpriteStream(id), scaleInView);

        var tile = ReadSheetSprite(id);
        if (tile == null)
            return null;

        int longest = Math.Max(tile.PixelWidth, tile.PixelHeight);
        if (!scaleInView && longest > 3 * Sprite.DefaultSize)
        {
            double scale = 3.0 * Sprite.DefaultSize / longest;
            tile = new TransformedBitmap(tile, new ScaleTransform(scale, scale));
        }
        tile.Freeze();
        return tile;
    }

    private BitmapSource? ReadSheetSprite(uint id)
    {
        var sheet = GetSheetData(id);
        if (sheet == null)
            return null;
        var image = ReadSheetPreview(sheet);
        var layout = GetSpriteLayout(sheet.SpriteType);
        int slot = (int)id - sheet.FirstSpriteid;
        var bounds = new Int32Rect(slot % layout.Cols * layout.SpriteSizeX,
            slot / layout.Cols * layout.SpriteSizeY, layout.SpriteSizeX, layout.SpriteSizeY);
        return new CroppedBitmap(image, bounds);
    }

    internal BitmapSource ReadSheetPreview(MainWindow.Catalog sheet)
    {
        Lazy<BitmapSource> image;
        lock (previewSheets)
        {
            if (!previewSheets.TryGetValue(sheet, out var cached) || cached.File != sheet.File)
            {
                if (previewSheets.Count >= 32)
                    previewSheets.Remove(previewSheets.Keys.First());
                cached = (sheet.File, new Lazy<BitmapSource>(() =>
                {
                    lock (sheet)
                    {
                        using var bitmap = sheet.LoadSpriteSheet();
                        return Utils.ToPreviewSource(bitmap);
                    }
                }));
                previewSheets[sheet] = cached;
            }
            image = cached.Image;
        }

        return image.Value;
    }
}
