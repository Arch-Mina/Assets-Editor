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

        public void Clear()
        {
            pending?.Abort();
            pending = null;
            foreach (var item in active.Keys)
                Remove(item);
        }

        private void Remove(ShowList item)
        {
            if (active.Remove(item, out var request))
            {
                request.Cancel();
                request.Dispose();
            }
            item.ClearThumbnail();
        }

        public void Refresh(ListView list, Action<ShowList> render)
        {
            if (pending != null)
                return;

            // Read realized rows after layout, including partially visible rows.
            pending = list.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                pending = null;
                var panel = Utils.FindVisualChild<VirtualizingPanel>(list);
                if (panel == null)
                {
                    Clear();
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
                        Remove(item);
                }
                foreach (var item in visible)
                {
                    if (!active.ContainsKey(item))
                        render(item);
                }
            }));
        }

        public async void Load(ShowList item, int frameCount, Func<int, BitmapSource> readFrame)
        {
            Remove(item);
            var request = new CancellationTokenSource();
            active.Add(item, request);
            var token = request.Token;
            try
            {
                await workers.WaitAsync(token);
                List<ImageSource> frames;
                try
                {
                    var dispatcher = Dispatcher.CurrentDispatcher;
                    frames = await Task.Run(() =>
                    {
                        var result = new List<ImageSource>();
                        for (int i = 0; i < frameCount; i++)
                        {
                            token.ThrowIfCancellationRequested();
                            var frame = readFrame(i);
                            if (frame != null)
                            {
                                result.Add(frame);
                                if (i == 0 && frameCount > 1)
                                    dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                                    {
                                        if (!token.IsCancellationRequested)
                                            item.Image = frame;
                                    }));
                            }
                        }
                        return result;
                    }, token);
                }
                finally
                {
                    workers.Release();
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
