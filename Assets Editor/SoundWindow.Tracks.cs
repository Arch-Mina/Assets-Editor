using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Assets_Editor.Audio;

namespace Assets_Editor;

public partial class SoundWindow
{
    private const string TrackFormat = "AssetsEditor.SoundTrack";
    private WaveRow movingTrack;
    private Border trackMarker;

    private void EnableTrackDrag(TextBlock label, DelayedEffect layer)
    {
        label.Cursor = Cursors.Hand;
        label.Background = System.Windows.Media.Brushes.Transparent;
        label.ToolTip = "Drag to reorder tracks";
        Point start = default;
        label.GiveFeedback += (_, e) =>
        {
            if (movingTrack == null || e.Effects != DragDropEffects.Move) return;
            e.UseDefaultCursors = false;
            Mouse.SetCursor(Cursors.Hand);
            e.Handled = true;
        };
        label.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!ReferenceEquals(draft, timelineSource) || !delayFields.ContainsKey(layer)) return;
            start = e.GetPosition(label);
            label.CaptureMouse();
            e.Handled = true;
        };
        label.PreviewMouseLeftButtonUp += (_, _) => label.ReleaseMouseCapture();
        label.MouseMove += (_, e) =>
        {
            if (!label.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
            var delta = e.GetPosition(label) - start;
            if (Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance &&
                Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance) return;
            label.ReleaseMouseCapture();
            movingTrack = lanes.Find(lane => ReferenceEquals(lane.Layer, layer));
            if (movingTrack == null) return;
            try
            {
                DragDrop.DoDragDrop(label, new DataObject(TrackFormat, true), DragDropEffects.Move);
            }
            finally
            {
                ClearTrackHighlight();
                movingTrack = null;
            }
        };
    }

    private void ClearTrackHighlight()
    {
        if (trackMarker?.Parent is Grid parent) parent.Children.Remove(trackMarker);
        trackMarker = null;
    }

    private int TrackDestination(DragEventArgs e)
    {
        if (movingTrack == null || !e.Data.GetDataPresent(TrackFormat) ||
            draft is not Ambience || !ReferenceEquals(timelineSource, draft)) return -1;
        int from = lanes.IndexOf(movingTrack);
        if (from <= 0) return -1;
        var point = e.GetPosition(TrackScroller);
        if (!new Rect(TrackScroller.RenderSize).Contains(point)) return -1;
        double y = e.GetPosition(Waves).Y;
        for (int index = 1; index < lanes.Count; index++)
        {
            var row = (FrameworkElement)Waves.Children[index];
            if (y < row.TranslatePoint(new Point(0, row.ActualHeight), Waves).Y)
                return index;
        }
        return lanes.Count - 1;
    }

    private void TrackDragOver(object sender, DragEventArgs e)
    {
        if (movingTrack == null) return;
        e.Handled = true;
        int destination = TrackDestination(e);
        int from = lanes.IndexOf(movingTrack);
        e.Effects = destination < 1 ? DragDropEffects.None : DragDropEffects.Move;
        ClearTrackHighlight();
        if (destination < 1) return;
        double y = e.GetPosition(TrackScroller).Y;
        if (y < 18) TrackScroller.LineUp();
        else if (y > TrackScroller.ActualHeight - 18) TrackScroller.LineDown();
        if (destination == from) return;
        var target = (Grid)lanes[destination].Parent;
        trackMarker = new Border
        {
            Height = 3,
            VerticalAlignment = destination < from ? VerticalAlignment.Top : VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
        trackMarker.SetResourceReference(BackgroundProperty, "PrimaryHueMidBrush");
        target.Children.Add(trackMarker);
    }

    private void TrackDragLeave(object sender, DragEventArgs e) => ClearTrackHighlight();

    private void TrackDrop(object sender, DragEventArgs e)
    {
        if (movingTrack == null) return;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        int destination = TrackDestination(e);
        int from = lanes.IndexOf(movingTrack);
        if (destination < 1 || from < 1) return;
        if (destination == from)
        {
            e.Effects = DragDropEffects.Move;
            return;
        }
        var ambience = (Ambience)draft;
        var source = movingTrack.Layer;
        var target = lanes[destination].Layer;
        if (!delayFields.TryGetValue(source, out var sourceBox) ||
            !delayFields.TryGetValue(target, out var targetBox) ||
            sourceBox.Parent is not DockPanel sourceRow || targetBox.Parent is not DockPanel targetRow ||
            sourceRow.Parent is not StackPanel rows || targetRow.Parent != rows) return;
        int oldIndex = rows.Children.IndexOf(sourceRow);
        int newIndex = rows.Children.IndexOf(targetRow);
        if (oldIndex < 0 || newIndex < 0 || from > ambience.Layers.Count ||
            destination > ambience.Layers.Count || !ReferenceEquals(ambience.Layers[from - 1], source)) return;

        ClearTrackHighlight();
        rows.Children.RemoveAt(oldIndex);
        rows.Children.Insert(newIndex, sourceRow);
        ambience.Layers.RemoveAt(from - 1);
        ambience.Layers.Insert(destination - 1, source);
        preview.MoveTrack(from, destination);
        lanes.RemoveAt(from);
        lanes.Insert(destination, movingTrack);
        var visual = Waves.Children[from];
        Waves.Children.RemoveAt(from);
        Waves.Children.Insert(destination, visual);
        e.Effects = DragDropEffects.Move;
    }
}
