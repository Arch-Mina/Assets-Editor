using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using Screen = System.Windows.Forms.Screen;

namespace Assets_Editor;

public partial class DatEditor
{
    private Rect? beforeFullScreen;
    private bool wasMaximized;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.F11 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                ToggleFullScreen();
        }
    }

    private void FullScreen_Click(object sender, RoutedEventArgs e) => ToggleFullScreen();

    private void CloseProgram_Click(object sender, RoutedEventArgs e) => Close();

    private void ToggleFullScreen()
    {
        var caption = (FrameworkElement)Template.FindName("Caption", this);
        if (beforeFullScreen is { } bounds)
        {
            beforeFullScreen = null;
            ClearValue(WindowChrome.WindowChromeProperty);
            ClearValue(ResizeModeProperty);
            caption.ClearValue(VisibilityProperty);
            PositionWindow(this, bounds);
            if (wasMaximized)
                WindowState = WindowState.Maximized;
        }
        else
        {
            var screen = Screen.FromHandle(new WindowInteropHelper(this).Handle);
            wasMaximized = WindowState == WindowState.Maximized;
            beforeFullScreen = RestoreBounds;
            WindowState = WindowState.Normal;
            caption.Visibility = Visibility.Collapsed;
            ResizeMode = ResizeMode.NoResize;
            WindowChrome.SetWindowChrome(this, null);
            FitFullScreen(screen);
        }
        FullScreenMenu.IsChecked = beforeFullScreen.HasValue;
    }

    private void FitFullScreen(Screen screen)
    {
        var pixels = screen.Bounds;
        var transform = PresentationSource.FromVisual(this)!.CompositionTarget.TransformFromDevice;
        var bounds = new Rect(transform.Transform(new Point(pixels.Left, pixels.Top)),
            transform.Transform(new Point(pixels.Right, pixels.Bottom)));
        MinWidth = Math.Min(workspaceMinimum.Width, bounds.Width);
        MinHeight = Math.Min(workspaceMinimum.Height, bounds.Height);
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
    }
}
