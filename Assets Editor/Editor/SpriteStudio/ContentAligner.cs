using System;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Assets_Editor.Editor.SpriteStudio
{
    public enum ContentAlignHorizontal
    {
        Left,
        Center,
        Right
    }

    public enum ContentAlignVertical
    {
        Top,
        Middle,
        Bottom
    }

    /// <summary>
    /// Shifts opaque sprite content inside a fixed-size canvas so animation frames share an anchor.
    /// Typical side-facing effect default: <see cref="ContentAlignHorizontal.Right"/> + <see cref="ContentAlignVertical.Middle"/>.
    /// </summary>
    public static class ContentAligner
    {
        /// <summary>
        /// Opaque AABB using alpha &gt; <paramref name="alphaThreshold"/> (0 = any non-transparent).
        /// </summary>
        public static bool TryGetOpaqueBounds(Image<Rgba32> image, out Rectangle bounds, byte alphaThreshold = 0)
        {
            if (image == null)
                throw new ArgumentNullException(nameof(image));

            int minX = image.Width;
            int minY = image.Height;
            int maxX = -1;
            int maxY = -1;

            image.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    for (int x = 0; x < row.Length; x++)
                    {
                        if (row[x].A <= alphaThreshold)
                            continue;

                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            });

            if (maxX < minX || maxY < minY)
            {
                bounds = default;
                return false;
            }

            bounds = new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
            return true;
        }

        /// <summary>
        /// Anchor point derived from content bounds for the chosen horizontal/vertical mode.
        /// X is exclusive right edge for Right; Y is inclusive bottom for Bottom.
        /// </summary>
        public static void GetContentAnchor(
            Rectangle contentBounds,
            ContentAlignHorizontal horizontal,
            ContentAlignVertical vertical,
            out int anchorX,
            out int anchorY)
        {
            anchorX = horizontal switch
            {
                ContentAlignHorizontal.Left => contentBounds.X,
                ContentAlignHorizontal.Center => contentBounds.X + contentBounds.Width / 2,
                ContentAlignHorizontal.Right => contentBounds.X + contentBounds.Width,
                _ => contentBounds.X + contentBounds.Width / 2
            };

            anchorY = vertical switch
            {
                ContentAlignVertical.Top => contentBounds.Y,
                ContentAlignVertical.Middle => contentBounds.Y + contentBounds.Height / 2,
                ContentAlignVertical.Bottom => contentBounds.Y + contentBounds.Height,
                _ => contentBounds.Y + contentBounds.Height / 2
            };
        }

        public static void GetCanvasAnchor(
            int canvasWidth,
            int canvasHeight,
            ContentAlignHorizontal horizontal,
            ContentAlignVertical vertical,
            out int anchorX,
            out int anchorY)
        {
            if (canvasWidth <= 0 || canvasHeight <= 0)
                throw new ArgumentOutOfRangeException(nameof(canvasWidth));

            anchorX = horizontal switch
            {
                ContentAlignHorizontal.Left => 0,
                ContentAlignHorizontal.Center => canvasWidth / 2,
                ContentAlignHorizontal.Right => canvasWidth,
                _ => canvasWidth / 2
            };

            anchorY = vertical switch
            {
                ContentAlignVertical.Top => 0,
                ContentAlignVertical.Middle => canvasHeight / 2,
                ContentAlignVertical.Bottom => canvasHeight,
                _ => canvasHeight / 2
            };
        }

        /// <summary>
        /// Computes pixel translation to place content at an absolute canvas anchor,
        /// or at an explicit reference anchor when provided.
        /// </summary>
        public static bool TryComputeDelta(
            Rectangle contentBounds,
            int canvasWidth,
            int canvasHeight,
            ContentAlignHorizontal horizontal,
            ContentAlignVertical vertical,
            int? referenceAnchorX,
            int? referenceAnchorY,
            out int deltaX,
            out int deltaY)
        {
            deltaX = 0;
            deltaY = 0;

            if (contentBounds.Width <= 0 || contentBounds.Height <= 0)
                return false;
            if (canvasWidth <= 0 || canvasHeight <= 0)
                return false;

            GetContentAnchor(contentBounds, horizontal, vertical, out int contentAx, out int contentAy);

            int targetAx = referenceAnchorX
                ?? GetCanvasAnchorX(canvasWidth, horizontal);
            int targetAy = referenceAnchorY
                ?? GetCanvasAnchorY(canvasHeight, vertical);

            deltaX = targetAx - contentAx;
            deltaY = targetAy - contentAy;
            return true;
        }

        private static int GetCanvasAnchorX(int canvasWidth, ContentAlignHorizontal horizontal)
        {
            GetCanvasAnchor(canvasWidth, 1, horizontal, ContentAlignVertical.Top, out int ax, out _);
            return ax;
        }

        private static int GetCanvasAnchorY(int canvasHeight, ContentAlignVertical vertical)
        {
            GetCanvasAnchor(1, canvasHeight, ContentAlignHorizontal.Left, vertical, out _, out int ay);
            return ay;
        }

        /// <summary>
        /// Normalized landmark within opaque bounds. Uses (width-1)/(height-1) so edges map to 0..1.
        /// Click outside the bounds is clamped onto the AABB before normalizing.
        /// </summary>
        public static bool TryGetNormalizedPivot(
            Rectangle contentBounds,
            int pivotX,
            int pivotY,
            out double u,
            out double v)
        {
            u = 0;
            v = 0;
            if (contentBounds.Width <= 0 || contentBounds.Height <= 0)
                return false;

            int clampedX = Math.Clamp(pivotX, contentBounds.X, contentBounds.X + contentBounds.Width - 1);
            int clampedY = Math.Clamp(pivotY, contentBounds.Y, contentBounds.Y + contentBounds.Height - 1);

            int denomX = Math.Max(1, contentBounds.Width - 1);
            int denomY = Math.Max(1, contentBounds.Height - 1);
            u = (clampedX - contentBounds.X) / (double)denomX;
            v = (clampedY - contentBounds.Y) / (double)denomY;
            return true;
        }

        public static void GetPivotFromNormalized(
            Rectangle contentBounds,
            double u,
            double v,
            out int pivotX,
            out int pivotY)
        {
            int denomX = Math.Max(1, contentBounds.Width - 1);
            int denomY = Math.Max(1, contentBounds.Height - 1);
            pivotX = contentBounds.X + (int)Math.Round(Math.Clamp(u, 0, 1) * denomX);
            pivotY = contentBounds.Y + (int)Math.Round(Math.Clamp(v, 0, 1) * denomY);
        }

        /// <summary>
        /// Delta that moves the content-relative pivot (u,v) onto (targetX, targetY).
        /// </summary>
        public static bool TryComputePivotDelta(
            Rectangle contentBounds,
            double u,
            double v,
            int targetX,
            int targetY,
            out int deltaX,
            out int deltaY)
        {
            deltaX = 0;
            deltaY = 0;
            if (contentBounds.Width <= 0 || contentBounds.Height <= 0)
                return false;

            GetPivotFromNormalized(contentBounds, u, v, out int pivotX, out int pivotY);
            deltaX = targetX - pivotX;
            deltaY = targetY - pivotY;
            return true;
        }

        /// <summary>
        /// Returns a new image with opaque content shifted. Canvas size is unchanged.
        /// Returns null when the sprite is fully transparent or already aligned (delta 0).
        /// </summary>
        public static Image<Rgba32> Align(
            Image<Rgba32> source,
            ContentAlignHorizontal horizontal,
            ContentAlignVertical vertical,
            int? referenceAnchorX = null,
            int? referenceAnchorY = null,
            byte alphaThreshold = 0,
            bool skipIfAlreadyAligned = true)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            if (!TryGetOpaqueBounds(source, out var bounds, alphaThreshold))
                return null;

            if (!TryComputeDelta(
                    bounds,
                    source.Width,
                    source.Height,
                    horizontal,
                    vertical,
                    referenceAnchorX,
                    referenceAnchorY,
                    out int deltaX,
                    out int deltaY))
                return null;

            if (skipIfAlreadyAligned && deltaX == 0 && deltaY == 0)
                return null;

            var aligned = new Image<Rgba32>(source.Width, source.Height);
            aligned.Mutate(ctx =>
                ctx.DrawImage(source, new Point(deltaX, deltaY), 1f));
            return aligned;
        }

        /// <summary>
        /// Align by manual pivot: shift so the content-normalized landmark lands on (targetX, targetY).
        /// </summary>
        public static Image<Rgba32> AlignToPivot(
            Image<Rgba32> source,
            double u,
            double v,
            int targetX,
            int targetY,
            byte alphaThreshold = 0,
            bool skipIfAlreadyAligned = true)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            if (!TryGetOpaqueBounds(source, out var bounds, alphaThreshold))
                return null;

            if (!TryComputePivotDelta(bounds, u, v, targetX, targetY, out int deltaX, out int deltaY))
                return null;

            if (skipIfAlreadyAligned && deltaX == 0 && deltaY == 0)
                return null;

            var aligned = new Image<Rgba32>(source.Width, source.Height);
            aligned.Mutate(ctx =>
                ctx.DrawImage(source, new Point(deltaX, deltaY), 1f));
            return aligned;
        }
    }
}
