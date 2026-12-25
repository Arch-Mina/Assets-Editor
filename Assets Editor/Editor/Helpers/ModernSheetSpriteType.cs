using System.Collections.Generic;
using System.Linq;

namespace Assets_Editor.Editor.Helpers
{
    /// <summary>
    /// Modern 384×384 atlas tile sizes. SpriteType indices match
    /// <see cref="DatEditor.SpriteSizes"/> so Sprite Studio sheets stay
    /// compatible with the rest of the v3 editor.
    /// </summary>
    public static class ModernSheetSpriteType
    {
        public const int AtlasPixelSize = DatEditor.SprSheetWidth;

        public static IReadOnlyList<(int w, int h)> OrderedTileSizes { get; } =
            DatEditor.SpriteSizes.Select(size => (size.Width, size.Height)).ToList();

        public static bool TryGetTileSize(int spriteTypeIndex, out int width, out int height)
        {
            if ((uint)spriteTypeIndex < (uint)DatEditor.SpriteSizes.Count)
            {
                var size = DatEditor.SpriteSizes[spriteTypeIndex];
                width = size.Width;
                height = size.Height;
                return true;
            }

            width = 0;
            height = 0;
            return false;
        }

        public static bool TryGetIndex(int width, int height, out int index)
        {
            index = DatEditor.SpriteSizes.FindIndex(size => size.Width == width && size.Height == height);
            return index >= 0;
        }

        public static bool IsAtlasCompatibleTileSize(int w, int h) =>
            TryGetIndex(w, h, out _);

        public static bool TryGetTileSize(MainWindow.Catalog catalog, out int width, out int height)
        {
            if (catalog != null && TryGetTileSize(catalog.SpriteType, out width, out height))
                return true;

            width = 0;
            height = 0;
            return false;
        }
    }
}
