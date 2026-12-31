using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Assets_Editor
{
    internal sealed class ObjectThumbnails
    {
        // Keep capacity for layout, input and rendering on busy machines.
        private static readonly SemaphoreSlim workers = new(Math.Max(2, Environment.ProcessorCount * 3 / 4));
        private readonly Dictionary<ShowList, CancellationTokenSource> active = [];
        private DispatcherOperation pending;
        private int pendingFirstFrames;
        private TaskCompletionSource? firstFramesReady;
        public bool CacheFirstFrames { get; init; }
        private const long FirstFrameBudget = 256L * 1024 * 1024;
        private long cachedBytes;
        private readonly LinkedList<(ShowList Item, BitmapSource Frame)> firstFrames = new();
        private readonly Dictionary<ShowList, LinkedListNode<(ShowList Item, BitmapSource Frame)>> cached = [];

        public void Clear()
        {
            Suspend();
            while (firstFrames.First is { } node)
                Remove(node.Value.Item);
        }

        public void Suspend()
        {
            pending?.Abort();
            pending = null;
            foreach (var item in active.Keys)
                Deactivate(item);
        }

        public void Remove(ShowList item)
        {
            if (cached.Remove(item, out var node))
            {
                firstFrames.Remove(node);
                cachedBytes -= FrameBytes(node.Value.Frame);
            }
            Deactivate(item);
        }

        private void Deactivate(ShowList item)
        {
            if (active.Remove(item, out var request))
            {
                request.Cancel();
                request.Dispose();
            }
            item.ClearThumbnail(cached.TryGetValue(item, out var node) ? node.Value.Frame : null);
        }

        private static long FrameBytes(BitmapSource frame) =>
            (long)frame.PixelWidth * frame.PixelHeight * 4;

        private void Remember(ShowList item, BitmapSource frame)
        {
            cached.Add(item, firstFrames.AddLast((item, frame)));
            cachedBytes += FrameBytes(frame);
            while (cachedBytes > FirstFrameBudget && firstFrames.First is { } oldest)
            {
                var (row, image) = oldest.Value;
                firstFrames.RemoveFirst();
                cached.Remove(row);
                cachedBytes -= FrameBytes(image);
                if (!active.ContainsKey(row))
                    row.ClearThumbnail();
            }
        }

        public void Refresh(ListView list, Action<ShowList> render)
        {
            if (pending != null)
                return;

            // Read realized rows after layout, including partially visible rows.
            pending = list.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                var panel = Utils.FindVisualChild<VirtualizingPanel>(list);
                if (panel is AssetTilePanel tiles)
                    panel = tiles.EnsurePresenter(list);
                pending = null;
                if (panel == null)
                {
                    Suspend();
                    return;
                }

                var visible = new HashSet<ShowList>();
                int count = VisualTreeHelper.GetChildrenCount(panel);
                for (int i = 0; i < count; i++)
                {
                    if (VisualTreeHelper.GetChild(panel, i) is ListViewItem { Content: ShowList item })
                        visible.Add(item);
                }

                foreach (var item in active.Keys)
                {
                    if (!visible.Contains(item))
                        Deactivate(item);
                }
                foreach (var item in visible)
                {
                    if (!active.ContainsKey(item))
                        render(item);
                }
            }));
        }

        private async Task<BitmapSource> ReadFrameAsync(Func<int, BitmapSource> readFrame, int frame, CancellationToken token)
        {
            await workers.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    var image = readFrame(frame);
                    if (!CacheFirstFrames || frame != 0 || image is not (CroppedBitmap or TransformedBitmap))
                        return image;

                    // A crop retains its entire source sheet. Keep only the first frame's pixels.
                    int stride = (image.PixelWidth * image.Format.BitsPerPixel + 7) / 8;
                    var pixels = new byte[stride * image.PixelHeight];
                    image.CopyPixels(pixels, stride, 0);
                    var copy = BitmapSource.Create(image.PixelWidth, image.PixelHeight, image.DpiX, image.DpiY,
                        image.Format, image.Palette, pixels, stride);
                    copy.Freeze();
                    return copy;
                }, token).ConfigureAwait(false);
            }
            finally
            {
                workers.Release();
            }
        }

        public async void Load(ShowList item, int frameCount, Func<int, BitmapSource> readFrame)
        {
            Deactivate(item);
            var request = new CancellationTokenSource();
            active.Add(item, request);
            var token = request.Token;
            try
            {
                var frames = new List<ImageSource>();
                if (cached.TryGetValue(item, out var node))
                {
                    firstFrames.Remove(node);
                    firstFrames.AddLast(node);
                    frames.Add(node.Value.Frame);
                }
                else if (frameCount > 0)
                {
                    if (pendingFirstFrames++ == 0)
                        firstFramesReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    try
                    {
                        var first = await ReadFrameAsync(readFrame, 0, token);
                        if (first != null && !token.IsCancellationRequested)
                        {
                            frames.Add(first);
                            if (CacheFirstFrames)
                                Remember(item, first);
                            if (frameCount > 1)
                                item.Image = first;
                        }
                    }
                    finally
                    {
                        if (--pendingFirstFrames == 0)
                            firstFramesReady!.SetResult();
                    }
                }

                // Recheck after each frame so scrolling can prioritize newly visible items.
                for (int i = 1; i < frameCount; i++)
                {
                    while (pendingFirstFrames > 0)
                        await firstFramesReady!.Task.WaitAsync(token);

                    var frame = await ReadFrameAsync(readFrame, i, token);
                    if (frame != null)
                        frames.Add(frame);
                }

                // Only the UI thread touches bindings and animation timers.
                if (!token.IsCancellationRequested)
                    item.Images = frames;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                    MainWindow.Log($"Unable to preview {item.Id}: {ex.Message}", "Error");
            }
        }
    }
}
