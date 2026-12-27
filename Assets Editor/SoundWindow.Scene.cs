using System;
using System.Windows;

using Assets_Editor.Audio;

namespace Assets_Editor;

public partial class SoundWindow
{
    private ItemGroupPreviewWindow sceneWindow;
    private uint VisibleCount => (uint)Math.Clamp(VisibleItems.Value ?? 0, 0, 34);

    internal void ToggleScenePlayback()
    {
        Listen(PlayButton, new RoutedEventArgs());
        UpdatePlayback();
    }

    internal void StopScenePlayback() => Stop(PlayButton, new RoutedEventArgs());

    private void OpenScene(object sender, RoutedEventArgs e)
    {
        if (draft is not ItemAmbience group) return;
        if (sceneWindow == null)
        {
            sceneWindow = new ItemGroupPreviewWindow(this, Editor);
            sceneWindow.Closed += (_, _) => sceneWindow = null;
            sceneWindow.Show();
            sceneWindow.UpdateItems(group, VisibleCount);
        }
        if (sceneWindow.WindowState == WindowState.Minimized)
            sceneWindow.WindowState = WindowState.Normal;
        sceneWindow.Activate();
    }

    private void RefreshScene()
    {
        if (sceneWindow == null) return;
        if (section == 3 && draft is ItemAmbience group)
            sceneWindow.UpdateItems(group, VisibleCount);
        else if (section != 3 || current == null)
            sceneWindow.Close();
    }

    private void VisibleItemsChanged(object sender, RoutedEventArgs e)
    {
        if (draft is not ItemAmbience group || section != 3 || updatingScene) return;
        RefreshScene();
        if (!ReferenceEquals(timelineSource, group)) return;
        if (Status.Text == "No loop for this item count.") Status.Text = "";
        var threshold = group.AtCount(VisibleCount);
        bool playing = preview.Active;
        bool paused = preview.Paused;
        double seconds = preview.Seconds;
        preview.Stop();
        ShowTimeline(group);
        if (threshold == null)
        {
            Status.Text = "No loop for this item count.";
            return;
        }
        if (playing)
            Try(() =>
            {
                preview.Seek(group, VisibleCount, seconds);
                if (!paused) preview.TogglePause();
            });
    }

    private bool updatingScene;
}
