using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Screen = System.Windows.Forms.Screen;

namespace Assets_Editor;

public static class EditorWindowBounds
{
    public static readonly DependencyProperty UseWorkAreaProperty = DependencyProperty.RegisterAttached(
        "UseWorkArea", typeof(bool), typeof(EditorWindowBounds), new PropertyMetadata(false, OnUseWorkAreaChanged));

    public static bool GetUseWorkArea(Window window) => (bool)window.GetValue(UseWorkAreaProperty);
    public static void SetUseWorkArea(Window window, bool value) => window.SetValue(UseWorkAreaProperty, value);

    private static void OnUseWorkAreaChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var window = (Window)target;
        window.SourceInitialized -= AttachHook;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            if ((bool)e.NewValue)
                window.SourceInitialized += AttachHook;
            return;
        }

        var source = HwndSource.FromHwnd(handle);
        if (source == null) return;
        if ((bool)e.NewValue)
            source.AddHook(WorkAreaHook);
        else
            source.RemoveHook(WorkAreaHook);
    }

    private static void AttachHook(object sender, EventArgs e)
    {
        var window = (Window)sender;
        window.SourceInitialized -= AttachHook;
        HwndSource.FromHwnd(new WindowInteropHelper(window).Handle).AddHook(WorkAreaHook);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public System.Drawing.Point Reserved;
        public System.Drawing.Point MaxSize;
        public System.Drawing.Point MaxPosition;
        public System.Drawing.Point MinTrackSize;
        public System.Drawing.Point MaxTrackSize;
    }

    private static IntPtr WorkAreaHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmGetMinMaxInfo = 0x0024;
        if (message == WmGetMinMaxInfo)
        {
            var screen = Screen.FromHandle(hwnd);
            var work = screen.WorkingArea;
            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            info.MaxPosition = new System.Drawing.Point(work.Left - screen.Bounds.Left, work.Top - screen.Bounds.Top);
            info.MaxSize = new System.Drawing.Point(work.Width, work.Height);
            Marshal.StructureToPtr(info, lParam, false);
            handled = true;
        }
        return IntPtr.Zero;
    }
}
