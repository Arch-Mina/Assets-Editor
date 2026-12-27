using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Globalization;
using System.Windows.Threading;
using Assets_Editor.Audio;
using MaterialDesignThemes.Wpf;
using NAudio.Vorbis;

namespace Assets_Editor;

public partial class SoundWindow
{
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly List<WaveRow> lanes = [];
    private static readonly SemaphoreSlim decoders = new(2);

    private readonly Dictionary<string, (float[] Peaks, double Duration)> waveCache = new();

    internal sealed class WaveRow : FrameworkElement
    {
        public string File;
        public double Duration, Pitch = 1, Delay;
        public bool Loop;
        public DelayedEffect Layer;
        public TextBlock Label;
        public Border Badge;
        public double Left, WidthOnAxis;
        public CancellationTokenSource Loading;
        private static readonly DependencyProperty WavePenProperty = RegisterPen("WavePen");
        private static readonly DependencyProperty BorderPenProperty = RegisterPen("BorderPen");

        private static DependencyProperty RegisterPen(string name) => DependencyProperty.Register(
            name, typeof(Pen), typeof(WaveRow), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public WaveRow()
        {
            SetResourceReference(WavePenProperty, "EditorWaveformPen");
            SetResourceReference(BorderPenProperty, "EditorTrackBorderPen");
        }

        private StreamGeometry waveform;
        private float[] samples = [];
        private double renderedWidth;
        private double renderedHeight;

        public void SetSamples(float[] peaks, double duration)
        {
            Duration = duration;
            samples = peaks;
            waveform = null;
            InvalidateVisual();
        }

        private void BuildWaveform()
        {
            renderedWidth = WidthOnAxis;
            renderedHeight = ActualHeight;
            double mid = ActualHeight / 2;
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                for (int i = 0; i < samples.Length; i++)
                {
                    double x = i * renderedWidth / samples.Length;
                    double height = samples[i] * mid;
                    context.BeginFigure(new Point(x, mid - height), false, false);
                    context.LineTo(new Point(x, mid + height), true, false);
                }
            }
            geometry.Freeze();
            waveform = geometry;
        }

        public void Position(double origin, double scale)
        {
            double left = (Delay - origin) * scale;
            double width = Math.Max(4, Duration / Pitch * scale);
            bool changed = left != Left || width != WidthOnAxis;
            Left = left;
            WidthOnAxis = width;
            if (Badge != null)
            {
                double right = Math.Min(ActualWidth, Left + WidthOnAxis);
                Badge.Visibility = Duration > 0 && Left + WidthOnAxis > 0 && Left < ActualWidth
                    ? Visibility.Visible : Visibility.Hidden;
                Canvas.SetLeft(Badge, Math.Max(0, right - Badge.DesiredSize.Width - 3));
            }
            if (changed) InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (Duration <= 0 || Left >= ActualWidth || Left + WidthOnAxis <= 0) return;
            if (waveform == null || renderedWidth != WidthOnAxis || renderedHeight != ActualHeight)
                BuildWaveform();
            dc.DrawRoundedRectangle(Brushes.Transparent, (Pen)GetValue(BorderPenProperty),
                new Rect(Left, 1, WidthOnAxis, Math.Max(0, ActualHeight - 2)), 3, 3);
            dc.PushTransform(new TranslateTransform(Left, 0));
            dc.DrawGeometry(null, (Pen)GetValue(WavePenProperty), waveform);
            dc.Pop();
        }
    }

    private const double LabelWidth = 146;
    private const double MuteWidth = 36;
    private bool updatingScroll;
    private double origin;
    private double zoom = 1;
    private double? panStart;
    private double panOrigin;
    private WaveRow draggedLane;
    private double dragStart;
    private double dragOrigin;
    private double dragScale;
    private double originalDelay;
    private bool dragging;
    private bool followPlayback = true;
    private ISoundEntry timelineSource;
    private double TimelineDuration => Math.Max(0.1, lanes.Select(l => l.Delay + l.Duration / l.Pitch).DefaultIfEmpty().Max());
    private const double MaxVisibleSeconds = 1800;
    private double VisibleDuration => dragging ? PlotWidth / dragScale : Math.Min(MaxVisibleSeconds, TimelineDuration / zoom);

    private static string TimeLabel(double seconds, bool precise = false)
    {
        double rounded = Math.Round(seconds, precise ? 1 : 4);
        if (rounded < 60)
            return rounded.ToString(precise ? "0.0" : "0.####", CultureInfo.CurrentCulture) + " s";
        return $"{(long)(rounded / 60)}:{(rounded % 60).ToString(precise ? "00.0" : "00.####", CultureInfo.CurrentCulture)}";
    }
    private double PlotWidth => Math.Max(1, lanes.Count > 0 && lanes[0].ActualWidth > 0
        ? lanes[0].ActualWidth : Ruler.ActualWidth - LabelWidth - SystemParameters.VerticalScrollBarWidth);
    private double Scale => PlotWidth / VisibleDuration;

    private void TimelineResized(object sender, SizeChangedEventArgs e) => RefreshAxis();

    private void RefreshAxis()
    {
        if (Ruler == null || lanes.Count == 0 || Ruler.ActualWidth <= LabelWidth) return;
        UpdateTimeScroll();
        Ruler.Children.Clear();
        double interval = Math.Pow(10, Math.Floor(Math.Log10(85 / Scale)));
        if (interval * Scale < 42) interval *= 5;
        else if (interval * Scale < 85) interval *= 2;
        if (interval >= 60) interval = Math.Ceiling(interval / 60) * 60;
        double first = Math.Ceiling(origin / interval) * interval;
        for (double time = first; time <= origin + VisibleDuration; time += interval)
        {
            double x = LabelWidth + (time - origin) * Scale;
            var tick = new Border { Width = 1, Height = 6 };
            tick.SetResourceReference(Border.BackgroundProperty, "MaterialDesignBody");
            Canvas.SetLeft(tick, x);
            Canvas.SetTop(tick, 21);
            Ruler.Children.Add(tick);
            var text = new TextBlock { Text = TimeLabel(time), FontSize = 11 };
            Canvas.SetLeft(text, x + 3);
            Ruler.Children.Add(text);
        }
        foreach (var lane in lanes) lane.Position(origin, Scale);
        MovePlayhead(preview.Active ? preview.Seconds : 0);
    }

    private void UpdateTimeScroll()
    {
        if (TimeScroll == null) return;
        updatingScroll = true;
        try
        {
            double page = VisibleDuration;
            TimeScroll.Margin = new Thickness(LabelWidth, 0,
                Math.Max(0, Timeline.ActualWidth - LabelWidth - PlotWidth), 0);
            TimeScroll.ViewportSize = page;
            TimeScroll.LargeChange = page * 0.9;
            TimeScroll.SmallChange = page / 20;
            TimeScroll.Maximum = lanes.Count == 0 ? 0 :
                Math.Max(origin, Math.Max(TimelineDuration, preview.Seconds) - page);
            TimeScroll.Value = origin;
        }
        finally { updatingScroll = false; }
    }

    private void TimeScrollChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingScroll || lanes.Count == 0) return;
        followPlayback = false;
        origin = e.NewValue;
        RefreshAxis();
    }

    private void MovePlayhead(double seconds)
    {
        double x = LabelWidth + (seconds - origin) * Scale;
        Playhead.Visibility = x >= LabelWidth && x <= LabelWidth + PlotWidth ? Visibility.Visible : Visibility.Hidden;
        Canvas.SetLeft(Playhead, x);
    }

    private void TimelineWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || lanes.Count == 0 || draggedLane != null) return;
        e.Handled = true;
        double x = Math.Clamp(e.GetPosition(Ruler).X - LabelWidth, 0, PlotWidth);
        double anchor = origin + x / Scale;
        double duration = Math.Clamp(VisibleDuration / Math.Pow(1.25, e.Delta / 120.0),
            Math.Min(0.1, TimelineDuration / 128), MaxVisibleSeconds);
        zoom = TimelineDuration / duration;
        PanTo(anchor - x / Scale);
    }

    private void PanTo(double seconds)
    {
        double end = Math.Max(TimelineDuration, preview.Seconds);
        followPlayback = false;
        origin = Math.Clamp(seconds, 0, Math.Max(0, end - VisibleDuration));
        RefreshAxis();
    }

    private void TimelineDown(object sender, MouseButtonEventArgs e)
    {
        if (lanes.Count == 0 || e.GetPosition(TimeScroll).Y >= 0) return;
        var point = e.GetPosition(Ruler);
        if (point.X > LabelWidth + PlotWidth) return;
        if (e.ChangedButton == MouseButton.Middle)
        {
            panStart = point.X;
            panOrigin = origin;
            Timeline.CaptureMouse();
            Timeline.Cursor = Cursors.SizeWE;
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.Left && point.X >= LabelWidth && point.X <= LabelWidth + PlotWidth)
        {
            e.Handled = true;
            draggedLane = lanes.FirstOrDefault(lane =>
            {
                if (lane.Layer == null || lane.Duration <= 0 || !delayFields.ContainsKey(lane.Layer)) return false;
                var local = e.GetPosition(lane);
                return local.Y >= 0 && local.Y <= lane.ActualHeight &&
                    local.X >= lane.Left && local.X <= lane.Left + lane.WidthOnAxis;
            });
            if (draggedLane == null)
            {
                SeekAt(point.X);
                return;
            }
            dragStart = point.X;
            dragOrigin = origin;
            dragScale = Scale;
            originalDelay = draggedLane.Delay;
            Timeline.CaptureMouse();
        }
    }

    private void SeekAt(double x)
    {
        double seconds = origin + (x - LabelWidth) / Scale;
        if (!lanes[0].Loop) seconds = Math.Min(seconds, TimelineDuration);
        Try(() =>
        {
            if (timelineSource == draft && !preview.Active)
            {
                readForm();
                double previousZoom = zoom;
                double previousOrigin = origin;
                ShowTimeline(draft);
                zoom = previousZoom;
                origin = previousOrigin;
            }
            var count = timelineSource is ItemAmbience ? VisibleCount : 1;
            preview.Seek(timelineSource, count, seconds);
            followPlayback = true;
            UpdatePlayback();
        });
    }

    private void TimelineMove(object sender, MouseEventArgs e)
    {
        if (panStart is double start)
            PanTo(panOrigin + (start - e.GetPosition(Ruler).X) / Scale);
        if (draggedLane == null) return;
        double delta = e.GetPosition(Ruler).X - dragStart;
        if (!dragging && Math.Abs(delta) < SystemParameters.MinimumHorizontalDragDistance) return;
        dragging = true;
        Timeline.Cursor = Cursors.SizeWE;
        double delay = Math.Clamp(Math.Round(originalDelay + delta / dragScale), 1, int.MaxValue / 1000);
        double duration = PlotWidth / dragScale;
        double newOrigin = Math.Max(0, Math.Max(dragOrigin, delay - duration * .95));
        if (newOrigin != origin)
        {
            origin = newOrigin;
            RefreshAxis();
        }
        if (draggedLane.Delay == delay) return;
        draggedLane.Delay = delay;
        draggedLane.Label.Text = $"#{draggedLane.Layer.EffectId} · {TimeLabel(delay)}";
        draggedLane.Position(origin, dragScale);
    }

    private void TimelineUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && draggedLane != null)
        {
            var lane = draggedLane;
            bool moved = dragging;
            draggedLane = null;
            Timeline.ReleaseMouseCapture();
            e.Handled = true;
            if (!moved)
            {
                SeekAt(e.GetPosition(Ruler).X);
                return;
            }
            double duration = PlotWidth / dragScale;
            lane.Layer.DelaySeconds = (uint)lane.Delay;
            delayFields[lane.Layer].Text = lane.Layer.DelaySeconds.ToString();
            zoom = TimelineDuration / duration;
            RefreshAxis();
            if (preview.Active)
                Try(() => preview.Seek(timelineSource, 1, preview.Seconds));
        }
        if (e.ChangedButton == MouseButton.Middle && panStart.HasValue)
        {
            Timeline.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void TimelineCaptureLost(object sender, MouseEventArgs e)
    {
        if (draggedLane != null)
        {
            dragging = false;
            origin = dragOrigin;
            draggedLane.Delay = originalDelay;
            draggedLane.Label.Text = $"#{draggedLane.Layer.EffectId} · {TimeLabel(originalDelay)}";
            RefreshAxis();
        }
        draggedLane = null;
        dragging = false;
        panStart = null;
        Timeline.Cursor = null;
    }

    private void StopPlayback()
    {
        preview.Stop();
        UpdatePlayback();
        ClearTimeline();
    }

    private void ClearTimeline()
    {
        ClearTrackHighlight();
        if (Timeline.IsMouseCaptured) Timeline.ReleaseMouseCapture();
        foreach (var lane in lanes) lane.Loading?.Cancel();
        lanes.Clear();
        Waves.Children.Clear();
        ClockLabel.Text = "";
        displayedTenths = -1;
        Ruler.Children.Clear();
        Playhead.Visibility = Visibility.Hidden;
        origin = 0;
        zoom = 1;
        followPlayback = true;
        timelineSource = null;
        UpdateTimeScroll();
    }

    private long displayedTenths = -1;
    private double displayedDuration = -1;

    private void UpdatePlayback()
    {
        PlayIcon.Kind = preview.Active && !preview.Paused ? PackIconKind.Pause : PackIconKind.Play;
        if (!preview.Active && activeButton != null)
        {
            activeButton.Content = "▶";
            activeButton = null;
        }
        double seconds = preview.Active ? preview.Seconds : 0;
        if (lanes.Count > 0)
        {
            if (!dragging && followPlayback && preview.Active && !preview.Paused && seconds > origin + VisibleDuration)
            {
                origin = seconds - VisibleDuration * .8;
                RefreshAxis();
            }
            if (preview.Active && !followPlayback && seconds > TimeScroll.Maximum + VisibleDuration)
                TimeScroll.Maximum = seconds - VisibleDuration + Math.Min(1, VisibleDuration / 4);
            MovePlayhead(seconds);
            long tenths = (long)Math.Round(seconds * 10);
            double duration = lanes[0].Loop ? 0 : TimelineDuration;
            if (displayedTenths == tenths && displayedDuration == duration) return;
            displayedTenths = tenths;
            displayedDuration = duration;
            var label = TimeLabel(seconds, true);
            if (!lanes[0].Loop) label += "  /  " + TimeLabel(duration, true);
            if (ClockLabel.Text != label) ClockLabel.Text = label;
        }
    }

    private void ShowTimeline(ISoundEntry entry)
    {
        if (!ReferenceEquals(timelineSource, entry)) preview.ResetTracks();
        ClearTimeline();
        timelineSource = entry;
        Clip Find(uint? id) => Bank.Clips.FirstOrDefault(c => c.Id == id);
        Clip Variant(Effect e) => Find(e?.Single?.ClipId ?? e?.Random?.ClipIds.FirstOrDefault());
        void Add(string name, Clip clip, DelayedEffect layer = null, Effect effect = null)
        {
            var row = new DockPanel();
            var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
            var track = preview.TrackAt(lanes.Count);
            var icon = new PackIcon { Width = 18, Height = 18 };
            var mute = new Button
            {
                Content = icon,
                Width = 30,
                Height = 30,
                Padding = new Thickness(0),
                Margin = new Thickness(4, 0, 2, 0),
                Style = (Style)FindResource("MaterialDesignIconButton")
            };
            label.Width = LabelWidth - MuteWidth;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(label);
            row.Children.Add(mute);
            if (layer != null) EnableTrackDrag(label, layer);
            var lane = new WaveRow
            {
                Label = label, Layer = layer, Delay = layer?.DelaySeconds ?? 0,
                ClipToBounds = true, Height = 38, Margin = new Thickness(0, 2, 0, 2)
            };
            void UpdateMute()
            {
                icon.Kind = track.Muted ? PackIconKind.VolumeOff : PackIconKind.VolumeHigh;
                mute.ToolTip = track.Muted ? "Unmute track" : "Mute track";
                lane.Opacity = track.Muted ? 0.4 : 1;
                if (lane.Badge != null) lane.Badge.Opacity = lane.Opacity;
            }
            mute.Click += (_, _) =>
            {
                track.Muted = !track.Muted;
                UpdateMute();
            };
            var plot = new Grid { ClipToBounds = true };
            plot.Children.Add(lane);
            if (effect?.Random != null)
            {
                var count = effect.Random.ClipIds.Count;
                var variants = new StackPanel { Orientation = Orientation.Horizontal };
                variants.Children.Add(new TextBlock { Text = count.ToString(), VerticalAlignment = VerticalAlignment.Center });
                variants.Children.Add(new PackIcon { Kind = PackIconKind.DiceMultiple, Width = 16, Height = 16,
                    Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                lane.Badge = new Border
                {
                    Child = variants, Padding = new Thickness(4, 1, 4, 1), CornerRadius = new CornerRadius(3),
                    ToolTip = $"{count} random variants"
                };
                lane.Badge.SetResourceReference(BackgroundProperty, "MaterialDesignPaper");
                var overlay = new Canvas();
                overlay.Children.Add(lane.Badge);
                Canvas.SetTop(lane.Badge, 4);
                lane.Badge.SizeChanged += (_, _) => lane.Position(origin, Scale);
                plot.Children.Add(overlay);
            }
            UpdateMute();
            row.Children.Add(plot);
            lane.SizeChanged += (_, _) => RefreshAxis();
            lanes.Add(lane);
            Waves.Children.Add(row);
            LoadWave(lane, clip);
        }
        switch (entry)
        {
            case Clip clip: Add("Clip", clip); break;
            case Music music: Add("Music", Find(music.ClipId)); break;
            case Effect effect: Add("Effect", Variant(effect), effect: effect); break;
            case ItemAmbience group:
                Add("Loop", Find(group.AtCount(VisibleCount)?.LoopId));
                break;
            case Ambience ambient:
                Add("Loop", Find(ambient.LoopId));
                foreach (var layer in ambient.Layers)
                {
                    var effect = Bank.Effects.FirstOrDefault(e => e.Id == layer.EffectId);
                    Add($"#{layer.EffectId} · {TimeLabel(layer.DelaySeconds)}", Variant(effect), layer, effect);
                }
                break;
        }
        if (entry is Ambience or ItemAmbience && lanes.Count > 0) lanes[0].Loop = true;
        RefreshAxis();
    }

    private void Started(Clip clip, double start, bool loop, float pitch, int index)
    {
        if (index >= lanes.Count) return;
        var lane = lanes[index];
        double previousDuration = TimelineDuration;
        if (lane.Layer == null) lane.Delay = start;
        lane.Loop = loop;
        lane.Pitch = pitch;
        LoadWave(lane, clip);
        if (previousDuration != TimelineDuration) RefreshAxis();
        else lane.Position(origin, Scale);
    }

    private void SetWave(WaveRow lane, float[] peaks, double duration)
    {
        double previousDuration = TimelineDuration;
        lane.SetSamples(peaks, duration);
        if (previousDuration != TimelineDuration) RefreshAxis();
        else lane.Position(origin, Scale);
    }

    private async void LoadWave(WaveRow lane, Clip clip)
    {
        if (clip == null || string.IsNullOrEmpty(clip.Filename) || clip.Filename == lane.File) return;
        lane.File = clip.Filename;
        lane.Loading?.Cancel();
        lane.Loading = new CancellationTokenSource();
        var token = lane.Loading.Token;
        try
        {
            string path = catalog.Source(clip.Filename);
            var file = new System.IO.FileInfo(path);
            string key = $"{path}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";
            if (waveCache.TryGetValue(key, out var cached))
            {
                SetWave(lane, cached.Peaks, cached.Duration);
                return;
            }
            await decoders.WaitAsync(token);
            try
            {
                var result = await Task.Run(() =>
                {
                    using var reader = new VorbisWaveReader(path);
                    var peaks = new float[768];
                    var buffer = new float[8192];
                    long samples = Math.Max(1, reader.Length / sizeof(float));
                    long offset = 0;
                    int read;
                    while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        for (int i = 0; i < read; i++, offset++)
                        {
                            int bin = (int)Math.Min(peaks.Length - 1, offset * peaks.Length / samples);
                            peaks[bin] = Math.Max(peaks[bin], Math.Abs(buffer[i]));
                        }
                    }
                    return (peaks, reader.TotalTime.TotalSeconds);
                }, token);
                token.ThrowIfCancellationRequested();
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested) return;
                    if (waveCache.Count >= 128 && !waveCache.ContainsKey(key))
                        waveCache.Remove(waveCache.Keys.First());
                    waveCache[key] = result;
                    SetWave(lane, result.peaks, result.TotalSeconds);
                });
            }
            finally { decoders.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!token.IsCancellationRequested) lane.ToolTip = ex.Message;
            }));
        }
    }
}
