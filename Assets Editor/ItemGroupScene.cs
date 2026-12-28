using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public partial class DatEditor
{
    internal BitmapSource ReadSceneSprite(uint id)
    {
        if (MainWindow.SprLists.TryGetValue((int)id, out var stream) && stream != null)
            return Utils.ToPreviewSource(stream);
        return ReadSheetSprite(id);
    }
}

internal sealed class ItemGroupScene
{
    private const int Tile = 32;
    private const int Columns = 15;
    private const int Rows = 11;
    private const int Width = Columns * Tile;
    private const int Height = Rows * Tile;
    private const int Stride = Width * 4;
    private readonly byte[] background = new byte[Stride * Height];
    private readonly byte[] pixels = new byte[Stride * Height];
    private readonly byte[] lighting = new byte[Width * Height * 3];
    private readonly List<Placement> placements = [];
    private readonly Dictionary<uint, Sprite> sprites = [];
    public WriteableBitmap Image { get; } = new(Width, Height, 96, 96, PixelFormats.Bgra32, null);

    private sealed record Sprite(int Width, int Height, byte[] Pixels);
    private Sprite player;
    private int playerLeft;
    private int playerTop;

    public void SetPlayer(DatEditor editor, Appearance appearance, StaticAssets.Outfit outfit)
    {
        player = null;
        if (appearance == null) return;
        var source = editor.RenderCreature(appearance.FrameGroup[0], outfit, appearance.Flags);
        if (source == null) return;
        SetCenterSprite(source, appearance.Flags?.Shift?.X ?? 0, appearance.Flags?.Shift?.Y ?? 0);
    }

    public void SetCenterSprite(BitmapSource source, int shiftX, int shiftY)
    {
        player = ConvertSprite(source);
        playerLeft = (Columns / 2 + 1) * Tile - player.Width - shiftX;
        playerTop = (Rows / 2 + 1) * Tile - player.Height - shiftY;
    }

    private sealed class Placement(Appearance item, int x, int y)
    {
        public readonly Appearance Item = item;
        public readonly int X = x;
        public readonly int Y = y;
        public int Frame;
        public int Direction = 1;
        public long NextFrame;

        public void Schedule(long now)
        {
            var animation = Item.FrameGroup[0].SpriteInfo.Animation;
            if (animation == null || animation.SpritePhase.Count < 2)
            {
                NextFrame = long.MaxValue;
                return;
            }
            var phase = animation.SpritePhase[Frame];
            long min = phase.HasDurationMin ? phase.DurationMin : phase.HasDurationMax ? phase.DurationMax : 100;
            long max = phase.HasDurationMax ? phase.DurationMax : min;
            NextFrame = now + Math.Max(1, Random.Shared.NextInt64(Math.Min(min, max), Math.Max(min, max) + 1));
        }

        public bool Animate(long now)
        {
            if (now < NextFrame) return false;
            var animation = Item.FrameGroup[0].SpriteInfo.Animation;
            int count = animation.SpritePhase.Count;
            if (count < 2) return false;
            if (animation.LoopType == ANIMATION_LOOP_TYPE.Pingpong &&
                (Frame + Direction < 0 || Frame + Direction >= count))
                Direction = -Direction;
            Frame = (Frame + Direction) % count;
            Schedule(now);
            return true;
        }
    }

    public ItemGroupScene()
    {
        var uri = new Uri("pack://application:,,,/Assets Editor;component/Resources/ItemGroupPreview.png");
        var source = new BitmapImage(uri);
        new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0).CopyPixels(background, Stride, 0);
    }

    public void Place(IReadOnlyCollection<uint> ids, int count)
    {
        placements.Clear();
        if (count == 0) return;
        var set = ids.ToHashSet();
        var available = MainWindow.appearances.Object.Where(item => set.Contains(item.Id) &&
            item.FrameGroup.FirstOrDefault()?.SpriteInfo is { SpriteId.Count: > 0 }).ToArray();
        if (available.Length == 0) return;
        var positions = Enumerable.Range(0, 49).Where(i => i != 24).ToArray();
        Random.Shared.Shuffle(positions);
        foreach (int index in positions.Take(count).Order())
        {
            var item = available[Random.Shared.Next(available.Length)];
            var placement = new Placement(item, Columns / 2 + index % 7 - 3, Rows / 2 + index / 7 - 3);
            placement.Schedule(Environment.TickCount64);
            placements.Add(placement);
        }
    }

    public bool Animate()
    {
        bool changed = false;
        long now = Environment.TickCount64;
        foreach (var placement in placements) changed |= placement.Animate(now);
        return changed;
    }

    private Sprite ReadSprite(DatEditor editor, uint id)
    {
        if (sprites.TryGetValue(id, out var sprite)) return sprite;
        var source = editor.ReadSceneSprite(id);
        if (source == null) return null;
        sprite = ConvertSprite(source);
        sprites[id] = sprite;
        return sprite;
    }

    private static Sprite ConvertSprite(BitmapSource source)
    {
        var image = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var data = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(data, image.PixelWidth * 4, 0);
        return new Sprite(image.PixelWidth, image.PixelHeight, data);
    }

    public void Draw(DatEditor editor)
    {
        Buffer.BlockCopy(background, 0, pixels, 0, pixels.Length);
        bool playerDrawn = false;
        foreach (var placement in placements)
        {
            if (!playerDrawn && player != null && (placement.Y > Rows / 2 ||
                placement.Y == Rows / 2 && placement.X > Columns / 2))
            {
                DrawSprite(player, playerLeft, playerTop);
                playerDrawn = true;
            }
            var group = placement.Item.FrameGroup[0];
            var info = group.SpriteInfo;
            int x = placement.X % Math.Max(1, (int)info.PatternWidth);
            int y = placement.Y % Math.Max(1, (int)info.PatternHeight);
            for (int layer = 0; layer < info.Layers; layer++)
            {
                int index = DatEditor.GetSpriteIndex(group, layer, x, y, 0, placement.Frame);
                if (index >= info.SpriteId.Count) break;
                var sprite = ReadSprite(editor, info.SpriteId[index]);
                if (sprite == null) continue;
                var shift = placement.Item.Flags?.Shift;
                int left = (placement.X + 1) * Tile - sprite.Width - (shift?.X ?? 0);
                int top = (placement.Y + 1) * Tile - sprite.Height - (shift?.Y ?? 0);
                DrawSprite(sprite, left, top);
            }
        }
        if (player != null && !playerDrawn) DrawSprite(player, playerLeft, playerTop);
        for (int i = 0, j = 0; i < pixels.Length; i += 4, j += 3)
        {
            pixels[i] = (byte)(pixels[i] * lighting[j] / 255);
            pixels[i + 1] = (byte)(pixels[i + 1] * lighting[j + 1] / 255);
            pixels[i + 2] = (byte)(pixels[i + 2] * lighting[j + 2] / 255);
        }
        Image.WritePixels(new Int32Rect(0, 0, Width, Height), pixels, Stride, 0);
    }

    private void DrawSprite(Sprite sprite, int left, int top)
    {
        for (int y = Math.Max(0, -top); y < Math.Min(sprite.Height, Height - top); y++)
        for (int x = Math.Max(0, -left); x < Math.Min(sprite.Width, Width - left); x++)
        {
            int src = (y * sprite.Width + x) * 4;
            int alpha = sprite.Pixels[src + 3];
            if (alpha == 0) continue;
            int dst = (y + top) * Stride + (x + left) * 4;
            for (int c = 0; c < 3; c++)
                pixels[dst + c] = (byte)((sprite.Pixels[src + c] * alpha + pixels[dst + c] * (255 - alpha)) / 255);
        }
    }

    // OTClient LightView::updatePixels uses tile centers and takes the maximum of each channel.
    public void SetLight(double daylight, int level, Color color)
    {
        if (player == null)
        {
            Array.Fill(lighting, (byte)255);
            return;
        }
        byte ambient = (byte)Math.Round(daylight * 255 / 100);
        if (ambient >= 250)
        {
            Array.Fill(lighting, ambient);
            return;
        }
        var grid = new byte[Columns * Rows * 3];
        Array.Fill(grid, ambient);
        void Add(double x, double y, int radius, Color tint)
        {
            if (radius <= 0) return;
            for (int row = 0; row < Rows; row++)
            for (int column = 0; column < Columns; column++)
            {
                double dx = column - x, dy = row - y;
                double intensity = Math.Min(1, (radius - Math.Sqrt(dx * dx + dy * dy)) * 0.2);
                if (intensity < 0.01) continue;
                int offset = (row * Columns + column) * 3;
                grid[offset] = Math.Max(grid[offset], (byte)(tint.B * intensity));
                grid[offset + 1] = Math.Max(grid[offset + 1], (byte)(tint.G * intensity));
                grid[offset + 2] = Math.Max(grid[offset + 2], (byte)(tint.R * intensity));
            }
        }
        Add(Columns / 2, Rows / 2, level, color);
        foreach (var placement in placements)
        {
            var light = placement.Item.Flags?.Light;
            if (light?.Brightness > 0 && light.Color < 216)
                Add(placement.X, placement.Y, (int)light.Brightness, Utils.Get8Bit((int)light.Color));
        }
        // Match the client's smooth light texture when scaling from tiles to pixels.
        for (int y = 0; y < Height; y++)
        {
            double v = Math.Clamp((y + 0.5) / Tile - 0.5, 0, Rows - 1);
            int y0 = (int)v, y1 = Math.Min(y0 + 1, Rows - 1);
            for (int x = 0; x < Width; x++)
            {
                double u = Math.Clamp((x + 0.5) / Tile - 0.5, 0, Columns - 1);
                int x0 = (int)u, x1 = Math.Min(x0 + 1, Columns - 1);
                for (int c = 0; c < 3; c++)
                {
                    int a = (y0 * Columns + x0) * 3 + c, b = (y1 * Columns + x0) * 3 + c;
                    int step = (x1 - x0) * 3;
                    double upper = grid[a] + (grid[a + step] - grid[a]) * (u - x0);
                    double lower = grid[b] + (grid[b + step] - grid[b]) * (u - x0);
                    lighting[(y * Width + x) * 3 + c] = (byte)Math.Round(upper + (lower - upper) * (v - y0));
                }
            }
        }
    }
}
