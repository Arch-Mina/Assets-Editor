using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public partial class DatEditor
{
    private readonly record struct TextureShape(int Width, int Height, int Layers, int X, int Y, int Z, int Frames)
    {
        public int Count => checked(Width * Height * Layers * X * Y * Z * Frames);

        public static TextureShape Read(SpriteInfo info, bool legacy) => legacy
            ? new((int)info.PatternWidth, (int)info.PatternHeight, (int)info.PatternLayers,
                (int)info.PatternX, (int)info.PatternY, (int)info.PatternZ, (int)info.PatternFrames)
            : new(1, 1, (int)info.Layers, (int)info.PatternWidth, (int)info.PatternHeight,
                (int)info.PatternDepth, Math.Max(1, info.Animation?.SpritePhase.Count ?? 0));

        public TextureShape Overlap(TextureShape next) => new(
            Math.Min(Width, next.Width), Math.Min(Height, next.Height), Math.Min(Layers, next.Layers),
            Math.Min(X, next.X), Math.Min(Y, next.Y), Math.Min(Z, next.Z), Math.Min(Frames, next.Frames));
    }

    private void ResizeTexture(FrameGroup group, SpriteInfo next)
    {
        var old = TextureShape.Read(group.SpriteInfo, IsLegacy);
        var shape = TextureShape.Read(next, IsLegacy);
        var keep = old.Overlap(shape);
        if (old.Count != group.SpriteInfo.SpriteId.Count || keep.Count <= 0 || shape.Count <= 0)
            throw new InvalidDataException("The sprite count does not match the texture dimensions.");

        var slots = new uint[shape.Count];
        if (!IsLegacy && keep.Count < slots.Length)
            Array.Fill(slots, group.SpriteInfo.SpriteId.Contains(EmptyDraftSlot)
                ? EmptyDraftSlot : FindTransparentTile(group.SpriteInfo));

        var resized = new FrameGroup { SpriteInfo = next };
        int Index(FrameGroup source, int tileY, int layer, int x, int y, int z, int frame) =>
            IsLegacy ? LegacyAppearance.GetSpriteIndex(source, 0, tileY, layer, x, y, z, frame)
                : GetSpriteIndex(source, layer, x, y, z, frame);

        // Tile X runs fastest. In legacy files tile (0, 0) is the bottom right corner.
        for (int frame = 0; frame < keep.Frames; frame++)
        for (int z = 0; z < keep.Z; z++)
        for (int y = 0; y < keep.Y; y++)
        for (int x = 0; x < keep.X; x++)
        for (int layer = 0; layer < keep.Layers; layer++)
        for (int tileY = 0; tileY < keep.Height; tileY++)
        {
            int from = Index(group, tileY, layer, x, y, z, frame);
            int to = Index(resized, tileY, layer, x, y, z, frame);
            for (int tileX = 0; tileX < keep.Width; tileX++)
                slots[to + tileX] = group.SpriteInfo.SpriteId[from + tileX];
        }
        next.SpriteId.Clear();
        next.SpriteId.AddRange(slots);
    }

    private readonly Dictionary<int, uint> transparentTiles = [];

    private bool FillEmptyTextureSlots()
    {
        var groups = CurrentObjectAppearance.FrameGroup.Select(group => group.SpriteInfo)
            .Where(info => info.SpriteId.Contains(EmptyDraftSlot)).ToArray();
        if (groups.Length == 0) return false;

        // Resolve every blank before modifying the draft, including groups with no assigned sprites.
        var blanks = groups.Select(FindTransparentTile).ToArray();
        for (int group = 0; group < groups.Length; group++)
        {
            var slots = groups[group].SpriteId;
            for (int index = 0; index < slots.Count; index++)
                if (slots[index] == EmptyDraftSlot) slots[index] = blanks[group];
        }
        return true;
    }

    private uint FindTransparentTile(SpriteInfo info)
    {
        int type = 0;
        foreach (uint id in info.SpriteId)
        {
            if (id == EmptyDraftSlot) continue;
            var sheet = GetSheetData(id) ?? throw new InvalidDataException("Missing sprite sheet.");
            type = sheet.SpriteType;
            break;
        }
        var size = SpriteSizes[type];
        bool IsTransparent(uint id)
        {
            if (id == EmptyDraftSlot || GetSheetData(id)?.SpriteType != type ||
                !MainWindow.SprLists.TryGetValue((int)id, out var stream))
                return false;
            var image = stream == null ? ReadSheetSprite(id) : Utils.ToPreviewSource(stream);
            return image != null && image.PixelWidth == size.Width && image.PixelHeight == size.Height &&
                VisiblePixels(image, ignoreMagenta: false).IsEmpty;
        }

        if (transparentTiles.TryGetValue(type, out var known) && IsTransparent(known))
            return known;
        foreach (uint id in info.SpriteId.Prepend(0u).Distinct())
            if (IsTransparent(id))
                return transparentTiles[type] = id;

        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);
        return transparentTiles[type] = AddImportedSpriteStreams([png])[0];
    }
}
