using System;
using System.Collections.Generic;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Assets_Editor.Editor.SpriteStudio
{
    public sealed class OpaqueIsland
    {
        public int MinX { get; set; }
        public int MinY { get; set; }
        public int MaxX { get; set; }
        public int MaxY { get; set; }
        public int PixelCount { get; set; }

        /// <summary>Local mask sized (Width x Height) relative to MinX/MinY.</summary>
        public bool[,] LocalMask { get; set; }

        public int Width => MaxX - MinX + 1;
        public int Height => MaxY - MinY + 1;
    }

    public sealed class OpaqueIslandDetectOptions
    {
        public byte AlphaThreshold { get; set; } = 1;
        public int MinPixelCount { get; set; } = 4;
        public int MinWidth { get; set; } = 1;
        public int MinHeight { get; set; } = 1;
        /// <summary>
        /// Halo in pixels for clustering nearby fragments into one frame.
        /// Two large primaries will not merge with each other even if close.
        /// </summary>
        public int MergeGap { get; set; } = 0;
        /// <summary>Extra transparent padding around each extracted island.</summary>
        public int Padding { get; set; } = 0;
        /// <summary>
        /// Islands with at least this many opaque pixels are "primary" frames and
        /// will not merge into each other (particles still merge into them).
        /// </summary>
        public int PrimaryMinPixels { get; set; } = 48;
    }

    /// <summary>
    /// Finds connected opaque regions (4-connected) in a spritesheet,
    /// then absorbs small satellite islands into nearby larger ones.
    /// </summary>
    public static class OpaqueIslandDetector
    {
        public static List<OpaqueIsland> Detect(Image<Rgba32> image, OpaqueIslandDetectOptions options = null)
        {
            options ??= new OpaqueIslandDetectOptions();
            var results = new List<OpaqueIsland>();
            if (image == null || image.Width <= 0 || image.Height <= 0)
                return results;

            int w = image.Width;
            int h = image.Height;
            byte alphaMin = options.AlphaThreshold;

            var opaque = new bool[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                opaque[y * w + x] = image[x, y].A >= alphaMin;

            // 1) Collect every opaque component (even 1px) — Min px applied after clustering
            var raw = FindComponents(opaque, w, h, minPixelCount: 1, minWidth: 1, minHeight: 1);

            // 2) Cluster nearby fragments (particles around / dispersed frames)
            int primaryMin = Math.Max(options.PrimaryMinPixels, options.MinPixelCount);
            var clustered = ClusterByProximity(raw, options.MergeGap, primaryMin);

            // 3) Drop leftover dust
            foreach (var island in clustered)
            {
                if (island.PixelCount < options.MinPixelCount)
                    continue;
                if (island.Width < options.MinWidth || island.Height < options.MinHeight)
                    continue;
                results.Add(island);
            }

            results.Sort((a, b) =>
            {
                int c = a.MinY.CompareTo(b.MinY);
                return c != 0 ? c : a.MinX.CompareTo(b.MinX);
            });

            return results;
        }

        /// <summary>
        /// Crops an island into a new image with optional transparent padding.
        /// Only pixels belonging to the island are copied.
        /// </summary>
        public static Image<Rgba32> Extract(Image<Rgba32> source, OpaqueIsland island, int padding = 0)
        {
            if (source == null || island == null)
                throw new ArgumentNullException();

            padding = Math.Max(0, padding);
            int outW = island.Width + padding * 2;
            int outH = island.Height + padding * 2;
            var output = new Image<Rgba32>(outW, outH);

            for (int y = 0; y < island.Height; y++)
            for (int x = 0; x < island.Width; x++)
            {
                if (!island.LocalMask[x, y])
                    continue;
                int sx = island.MinX + x;
                int sy = island.MinY + y;
                if (sx < 0 || sy < 0 || sx >= source.Width || sy >= source.Height)
                    continue;
                output[x + padding, y + padding] = source[sx, sy];
            }

            return output;
        }

        private static List<OpaqueIsland> FindComponents(
            bool[] opaque, int w, int h, int minPixelCount, int minWidth, int minHeight)
        {
            var results = new List<OpaqueIsland>();
            var visited = new bool[w * h];
            var queue = new Queue<int>();

            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int start = y * w + x;
                if (!opaque[start] || visited[start])
                    continue;

                var pixels = new List<(int X, int Y)>();
                queue.Enqueue(start);
                visited[start] = true;

                int minX = x, maxX = x, minY = y, maxY = y;
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue();
                    int cx = i % w;
                    int cy = i / w;
                    pixels.Add((cx, cy));
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;

                    TryEnqueue(cx - 1, cy);
                    TryEnqueue(cx + 1, cy);
                    TryEnqueue(cx, cy - 1);
                    TryEnqueue(cx, cy + 1);

                    void TryEnqueue(int nx, int ny)
                    {
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                            return;
                        int ni = ny * w + nx;
                        if (visited[ni] || !opaque[ni])
                            return;
                        visited[ni] = true;
                        queue.Enqueue(ni);
                    }
                }

                if (pixels.Count < minPixelCount)
                    continue;

                int islandW = maxX - minX + 1;
                int islandH = maxY - minY + 1;
                if (islandW < minWidth || islandH < minHeight)
                    continue;

                var mask = new bool[islandW, islandH];
                foreach (var (px, py) in pixels)
                    mask[px - minX, py - minY] = true;

                results.Add(new OpaqueIsland
                {
                    MinX = minX,
                    MinY = minY,
                    MaxX = maxX,
                    MaxY = maxY,
                    PixelCount = pixels.Count,
                    LocalMask = mask
                });
            }

            return results;
        }

        /// <summary>
        /// Union-find cluster: islands within MergeGap of each other join transitively.
        /// Two primaries (large islands) never join each other — only particles do.
        /// </summary>
        private static List<OpaqueIsland> ClusterByProximity(
            List<OpaqueIsland> islands, int margin, int primaryMinPixels)
        {
            if (islands.Count <= 1)
                return islands;

            margin = Math.Max(0, margin);
            primaryMinPixels = Math.Max(1, primaryMinPixels);
            int n = islands.Count;
            var parent = new int[n];
            for (int i = 0; i < n; i++)
                parent[i] = i;

            int Find(int i)
            {
                while (parent[i] != i)
                {
                    parent[i] = parent[parent[i]];
                    i = parent[i];
                }
                return i;
            }

            void Union(int a, int b)
            {
                int ra = Find(a);
                int rb = Find(b);
                if (ra != rb)
                    parent[rb] = ra;
            }

            bool IsPrimary(OpaqueIsland island) => island.PixelCount >= primaryMinPixels;

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    // Never glue two solid frames together
                    if (IsPrimary(islands[i]) && IsPrimary(islands[j]))
                        continue;

                    if (ShouldCluster(islands[i], islands[j], margin))
                        Union(i, j);
                }
            }

            var groups = new Dictionary<int, List<int>>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(i);
                if (!groups.TryGetValue(root, out var list))
                {
                    list = new List<int>();
                    groups[root] = list;
                }
                list.Add(i);
            }

            var result = new List<OpaqueIsland>();
            foreach (var indices in groups.Values)
            {
                OpaqueIsland merged = CloneIsland(islands[indices[0]]);
                for (int k = 1; k < indices.Count; k++)
                    merged = MergeIslands(merged, islands[indices[k]]);
                result.Add(merged);
            }

            return result;
        }

        private static bool ShouldCluster(OpaqueIsland a, OpaqueIsland b, int margin)
        {
            // Contained / nested (particles inside another box)
            if (IsContained(a, b, margin) || IsContained(b, a, margin))
                return true;

            // Nearby boxes (dispersed particles of one frame)
            if (margin > 0 && BBoxDistance(a, b) <= margin)
                return true;

            return false;
        }

        private static bool IsContained(OpaqueIsland inner, OpaqueIsland outer, int margin)
        {
            return inner.MinX >= outer.MinX - margin &&
                   inner.MaxX <= outer.MaxX + margin &&
                   inner.MinY >= outer.MinY - margin &&
                   inner.MaxY <= outer.MaxY + margin;
        }

        private static int BBoxDistance(OpaqueIsland a, OpaqueIsland b)
        {
            int dx = 0;
            if (a.MaxX < b.MinX)
                dx = b.MinX - a.MaxX - 1;
            else if (b.MaxX < a.MinX)
                dx = a.MinX - b.MaxX - 1;

            int dy = 0;
            if (a.MaxY < b.MinY)
                dy = b.MinY - a.MaxY - 1;
            else if (b.MaxY < a.MinY)
                dy = a.MinY - b.MaxY - 1;

            return Math.Max(dx, dy);
        }

        private static OpaqueIsland CloneIsland(OpaqueIsland src)
        {
            int w = src.Width;
            int h = src.Height;
            var mask = new bool[w, h];
            Array.Copy(src.LocalMask, mask, src.LocalMask.Length);
            return new OpaqueIsland
            {
                MinX = src.MinX,
                MinY = src.MinY,
                MaxX = src.MaxX,
                MaxY = src.MaxY,
                PixelCount = src.PixelCount,
                LocalMask = mask
            };
        }

        private static OpaqueIsland MergeIslands(OpaqueIsland a, OpaqueIsland b)
        {
            int minX = Math.Min(a.MinX, b.MinX);
            int minY = Math.Min(a.MinY, b.MinY);
            int maxX = Math.Max(a.MaxX, b.MaxX);
            int maxY = Math.Max(a.MaxY, b.MaxY);
            int w = maxX - minX + 1;
            int h = maxY - minY + 1;
            var mask = new bool[w, h];

            CopyMaskInto(mask, a, minX, minY);
            CopyMaskInto(mask, b, minX, minY);

            return new OpaqueIsland
            {
                MinX = minX,
                MinY = minY,
                MaxX = maxX,
                MaxY = maxY,
                PixelCount = a.PixelCount + b.PixelCount,
                LocalMask = mask
            };
        }

        private static void CopyMaskInto(bool[,] dest, OpaqueIsland src, int originX, int originY)
        {
            for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
            {
                if (!src.LocalMask[x, y])
                    continue;
                dest[src.MinX + x - originX, src.MinY + y - originY] = true;
            }
        }
    }
}
