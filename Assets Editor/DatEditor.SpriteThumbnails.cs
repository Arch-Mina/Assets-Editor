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
    private const int MaxPreviewSheets = 128;
    private readonly LinkedList<MainWindow.Catalog> previewOrder = new();
    private readonly Dictionary<MainWindow.Catalog, (string File, Lazy<BitmapSource> Image,
        LinkedListNode<MainWindow.Catalog> Node)> previewSheets = [];

    private static bool ScaleInView(System.Windows.Controls.ListView list) =>
        list.View == null && (RenderCapability.Tier >> 16) >= 2;

    private BitmapSource? ReadObjectThumbnail(uint[] ids, bool scaleInView)
    {
        if (ids.Length == 1)
            return ReadSpriteThumbnail(ids[0], scaleInView);

        var layers = ids.Select(id => ReadSpriteThumbnail(id, scaleInView)).OfType<BitmapSource>().ToArray();
        if (layers.Length == 0)
            return null;
        return ComposeLayers(layers);
    }

    private static BitmapSource ComposeLayers(BitmapSource[] layers)
    {
        int width = layers.Max(layer => layer.PixelWidth);
        int height = layers.Max(layer => layer.PixelHeight);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            foreach (var layer in layers)
                context.DrawImage(layer, new Rect(width - layer.PixelWidth, height - layer.PixelHeight,
                    layer.PixelWidth, layer.PixelHeight));
        }
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return image;
    }

    private BitmapSource? ReadSpriteThumbnail(uint id, bool scaleInView)
    {
        if (id == EmptyDraftSlot) return null;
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
        if ((uint)sheet.SpriteType >= SpriteSizes.Count)
            throw new System.IO.InvalidDataException($"Invalid sprite type in {sheet.File}.");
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
            if (previewSheets.TryGetValue(sheet, out var cached))
            {
                previewOrder.Remove(cached.Node);
                previewOrder.AddLast(cached.Node);
            }
            else
            {
                if (previewSheets.Count >= MaxPreviewSheets)
                {
                    previewSheets.Remove(previewOrder.First!.Value);
                    previewOrder.RemoveFirst();
                }
                cached.Node = previewOrder.AddLast(sheet);
            }

            if (cached.Image == null || cached.File != sheet.File)
            {
                cached = (sheet.File, new Lazy<BitmapSource>(() =>
                {
                    lock (sheet)
                    {
                        using var bitmap = sheet.LoadSpriteSheet();
                        return Utils.ToPreviewSource(bitmap);
                    }
                }), cached.Node);
                previewSheets[sheet] = cached;
            }
            image = cached.Image;
        }

        return image.Value;
    }
}
