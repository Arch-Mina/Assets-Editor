using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        public sealed class PaneLayout
        {
            public int Column { get; set; }
            public int Row { get; set; }
            public double Width { get; set; }
            public double Height { get; set; } = 1;
            public bool Hidden { get; set; }
            public bool TileView { get; set; }
            public bool AnimateOnHover { get; set; }
            public bool DisableAutoDock { get; set; }
            public Rect? FloatingBounds { get; set; }
        }

        private sealed record Pane(HeaderedContentControl View, MenuItem Menu, PaneLayout Layout)
        {
            public Window? FloatingWindow { get; set; }
            public bool Docked => !Layout.Hidden && Layout.FloatingBounds == null;
        }

        private readonly List<Pane> panes = [];
        private bool closingPanes;
        private Size workspaceMinimum;

        private void InitializePanes()
        {
            var settings = MainWindow.SettingsList;
            if (settings.EditorBounds is { } bounds && !bounds.IsEmpty &&
                bounds.Width > 0 && bounds.Height > 0 &&
                double.IsFinite(bounds.Right + bounds.Bottom) &&
                Math.Abs(bounds.X) < int.MaxValue && Math.Abs(bounds.Y) < int.MaxValue)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                SourceInitialized += (_, _) =>
                {
                    PositionWindow(this, bounds);
                    if (settings.EditorMaximized)
                        WindowState = WindowState.Maximized;
                };
            }
            else
            {
                SourceInitialized += (_, _) =>
                {
                    var work = SystemParameters.WorkArea;
                    if (Width > work.Width || Height > work.Height)
                        PositionWindow(this, new Rect(work.Left, work.Top, Width, Height));
                };
            }
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
            Closed += (_, _) => Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
            InitialPanels.Children.Clear();
            MainContent.Children.Remove(InitialPanels);
            AddPane(ObjectsPane, ObjectsListMenu, 0, 245);
            AddPane(PropertiesPane, ObjectPropertiesMenu, 1, 730);
            AddPane(SpritesPane, SpriteListMenu, 2, 225);
            TemplatesPane.Content = new TemplatesWindow(this);
            AddPane(TemplatesPane, TemplatesMenu, 2, 270);
            ChatPane.Loaded += (_, _) => ChatPane.Content ??= new AssetChat(this);
            AddPane(ChatPane, ChatMenu, 2, 540);
            ProficiencyMenu.Visibility = IsModern ? Visibility.Visible : Visibility.Collapsed;
            RestoreAssetView(ObjectsPane, ObjListView);
            RestoreAssetView(SpritesPane, SprListView);
            SpritesPane.Loaded += (_, _) => UpdateSpriteLock();
            if (IsModern)
                SpritesPane.Tag = "SpriteHelp";
            ObjListView.SizeChanged += ResizeSpriteColumn;
            SprListView.SizeChanged += ResizeSpriteColumn;

            BuildWorkspace();
            if (panes.Any(p => !p.Layout.Hidden && p.Layout.FloatingBounds.HasValue))
                ContentRendered += RestoreFloatingPanes;
        }

        private static void ResizeSpriteColumn(object sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged)
                ResizeSpriteColumn((ListView)sender);
        }

        private static void ResizeSpriteColumn(ListView list)
        {
            if (list.View is not GridView view)
                return;
            var columns = view.Columns;
            var sprite = columns[columns.Count - 1];
            var otherWidths = columns.Where(c => c != sprite).Sum(c => c.Width);
            sprite.Width = Math.Max(32, list.ActualWidth - otherWidths - SystemParameters.VerticalScrollBarWidth - 12);
        }

        private void AddPane(HeaderedContentControl view, MenuItem menu, int column, double width)
        {
            var saved = MainWindow.SettingsList.EditorLayout?.GetValueOrDefault(view.Name);
            const int limit = 5;
            var layout = saved is { Column: >= 0, Row: >= 0, Width: > 0 and < 100000, Height: > 0 and < 100000 }
                && saved.Column < limit && saved.Row < limit
                ? saved : new PaneLayout { Column = column, Width = width };
            if ((view == TemplatesPane || view == ChatPane) && layout != saved)
            {
                layout.Hidden = view == ChatPane || !MainWindow.SettingsList.TemplatesVisible;
                layout.Row = panes.Count(p => p.Layout.Column == column);
                layout.FloatingBounds = view == ChatPane ? new Rect(120, 100, 560, 720) : new Rect(100, 100, 440, 420);
            }
            if (layout.FloatingBounds is { } bounds && (bounds.IsEmpty || !double.IsFinite(bounds.Width + bounds.Height + bounds.X + bounds.Y)))
                layout.FloatingBounds = null;
            var pane = new Pane(view, menu, layout);
            panes.Add(pane);
            view.Header = menu.Header;
            view.Loaded += (_, _) => UpdateAutoDock(pane);
            menu.IsChecked = !layout.Hidden;
            menu.Click += (_, _) => SetPaneVisible(pane, menu.IsChecked);
        }

        private void RestoreFloatingPanes(object? sender, EventArgs e)
        {
            ContentRendered -= RestoreFloatingPanes;
            foreach (var pane in panes.Where(p => !p.Layout.Hidden && p.Layout.FloatingBounds.HasValue))
                FloatPane(pane, pane.Layout.FloatingBounds!.Value);
        }

        private void SavePaneLayout()
        {
            closingPanes = true;
            foreach (var pane in panes)
            {
                if (pane.FloatingWindow is { } window)
                    pane.Layout.FloatingBounds = window.RestoreBounds;
            }
            MainWindow.SettingsList.EditorLayout = panes.ToDictionary(p => p.View.Name, p => p.Layout);
            MainWindow.SettingsList.TemplatesVisible = !panes.Single(p => p.View == TemplatesPane).Layout.Hidden;
            var bounds = beforeFullScreen ?? RestoreBounds;
            if (!bounds.IsEmpty)
            {
                MainWindow.SettingsList.EditorBounds = bounds;
                if (beforeFullScreen.HasValue)
                    MainWindow.SettingsList.EditorMaximized = wasMaximized;
                else if (WindowState != WindowState.Minimized)
                    MainWindow.SettingsList.EditorMaximized = WindowState == WindowState.Maximized;
            }
            MainWindow.SaveEditorSettings();
        }

        private void ClosePane_Click(object sender, RoutedEventArgs e)
        {
            var view = ((Button)sender).TemplatedParent;
            SetPaneVisible(panes.Single(p => p.View == view), false);
        }

        private void SetPaneVisible(Pane pane, bool visible)
        {
            pane.Menu.IsChecked = visible;
            pane.Layout.Hidden = !visible;
            if (!visible && pane.FloatingWindow is { } window)
                window.Close();
            else if (visible && pane.Layout.FloatingBounds is { } bounds)
                FloatPane(pane, bounds);
            else
                BuildWorkspace();
        }

        private void FloatPane(Pane pane, Rect bounds)
        {
            pane.Layout.FloatingBounds = bounds;
            var view = pane.View;
            if (view.Parent is Grid grid)
                grid.Children.Remove(view);

            var window = new Window
            {
                Owner = this,
                Title = (string)view.Header,
                Style = (Style)FindResource("EditorWindow"),
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.CanResize,
                ShowInTaskbar = false,
                MinWidth = view.MinWidth,
                MinHeight = view.MinHeight,
                Content = view
            };
            window.SetBinding(IsEnabledProperty, new Binding(nameof(IsHitTestVisible)) { Source = MainContent });
            window.PreviewKeyDown += HistoryKeyDown;
            window.Closing += (_, _) => pane.Layout.FloatingBounds = window.RestoreBounds;
            window.Closed += (_, _) =>
            {
                window.Content = null;
                pane.FloatingWindow = null;
                if (closingPanes)
                    return;
                pane.Layout.Hidden = true;
                pane.Menu.IsChecked = false;
            };
            pane.FloatingWindow = window;
            window.ApplyTemplate();
            if (window.Template.FindName("Caption", window) is DockPanel caption)
            {
                System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(caption, true);
                caption.MouseLeftButtonDown += PaneHeader_MouseDown;
                caption.MouseLeftButtonUp += PaneHeader_MouseUp;
                caption.MouseMove += PaneHeader_MouseMove;
            }
            PositionWindow(window, bounds);
            window.Show();
        }

        private void DisplaySettingsChanged(object? sender, EventArgs e)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (IsVisible && beforeFullScreen.HasValue)
                    FitFullScreen(Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle));
                else if (IsVisible && WindowState == WindowState.Normal)
                    PositionWindow(this, new Rect(Left, Top, ActualWidth, ActualHeight));
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        private void PositionWindow(Window window, Rect bounds)
        {
            var transform = PresentationSource.FromVisual(this)!.CompositionTarget.TransformToDevice;
            var origin = transform.Transform(bounds.Location);
            var screen = Forms.Screen.FromPoint(new System.Drawing.Point((int)origin.X, (int)origin.Y));
            var screenBounds = screen.Bounds;
            if (origin.X >= screenBounds.Right || origin.Y >= screenBounds.Bottom ||
                bounds.Right * transform.M11 <= screenBounds.Left || bounds.Bottom * transform.M22 <= screenBounds.Top)
                screen = Forms.Screen.PrimaryScreen ?? screen;
            var area = screen.WorkingArea;
            var work = new Rect(area.X / transform.M11, area.Y / transform.M22,
                                area.Width / transform.M11, area.Height / transform.M22);
            if (window == this)
            {
                MinWidth = Math.Min(workspaceMinimum.Width, work.Width);
                MinHeight = Math.Min(workspaceMinimum.Height, work.Height);
            }
            window.Width = Math.Max(window.MinWidth, Math.Min(bounds.Width, work.Width));
            window.Height = Math.Max(window.MinHeight, Math.Min(bounds.Height, work.Height));
            window.Left = Math.Max(work.Left, Math.Min(bounds.Left, work.Right - window.Width));
            window.Top = Math.Max(work.Top, Math.Min(bounds.Top, work.Bottom - window.Height));
        }

        private void BuildWorkspace()
        {
            foreach (Grid column in Workspace.Children.OfType<Grid>())
                column.Children.Clear();
            Workspace.Children.Clear();
            Workspace.ColumnDefinitions.Clear();

            var columns = panes.Where(p => p.Docked).GroupBy(p => p.Layout.Column).OrderBy(g => g.Key);
            foreach (var group in columns)
            {
                var column = new Grid();
                var rows = group.OrderBy(p => p.Layout.Row).ToArray();
                if (Workspace.ColumnDefinitions.Count > 0)
                    AddSplitter(Workspace, true);
                var width = new ColumnDefinition
                {
                    MinWidth = rows.Max(p => p.View.MinWidth),
                    Width = new GridLength(rows[0].Layout.Width, GridUnitType.Star)
                };
                Grid.SetColumn(column, Workspace.ColumnDefinitions.Count);
                Workspace.ColumnDefinitions.Add(width);
                Workspace.Children.Add(column);

                foreach (var pane in rows)
                {
                    if (column.RowDefinitions.Count > 0)
                        AddSplitter(column, false);
                    Grid.SetRow(pane.View, column.RowDefinitions.Count);
                    column.RowDefinitions.Add(new RowDefinition
                    {
                        MinHeight = pane.View.MinHeight,
                        Height = new GridLength(pane.Layout.Height, GridUnitType.Star)
                    });
                    column.Children.Add(pane.View);
                }
            }

            MinWidth = Math.Max(780, Workspace.ColumnDefinitions.Sum(c => c.MinWidth) + 32);
            MinHeight = Math.Max(480, Workspace.Children.OfType<Grid>()
                .Select(g => g.RowDefinitions.Sum(r => r.MinHeight) + 114).DefaultIfEmpty().Max());
            workspaceMinimum = new Size(MinWidth, MinHeight);
        }

        private void AddSplitter(Grid grid, bool vertical)
        {
            var splitter = new GridSplitter
            {
                ResizeDirection = vertical ? GridResizeDirection.Columns : GridResizeDirection.Rows,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent
            };
            if (vertical)
            {
                Grid.SetColumn(splitter, grid.ColumnDefinitions.Count);
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6), MinWidth = 6 });
            }
            else
            {
                Grid.SetRow(splitter, grid.RowDefinitions.Count);
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6), MinHeight = 6 });
            }
            splitter.DragCompleted += (_, _) =>
            {
                foreach (var pane in panes.Where(p => p.Docked))
                {
                    var column = (Grid)pane.View.Parent;
                    pane.Layout.Width = Workspace.ColumnDefinitions[Grid.GetColumn(column)].Width.Value;
                    pane.Layout.Height = column.RowDefinitions[Grid.GetRow(pane.View)].Height.Value;
                }
            };
            grid.Children.Add(splitter);
        }

        private readonly record struct DockTarget(Pane Anchor, Dock Side, Rect Highlight);
        private Point dragOrigin;
        private Pane? dragging;
        private DockTarget? destination;
        private Rect? highlightedArea;

        private void ObjectTabs_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ((UniformGrid)sender).Columns = e.NewSize.Width < 240 ? 2 : 4;
        }

        private void PaneHeader_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var pane = (HeaderedContentControl)((FrameworkElement)sender).TemplatedParent;
            if (pane.Template.FindName("HeaderTools", pane) is not DockPanel tools ||
                pane.Template.FindName("PaneTitle", pane) is not Border title)
                return;

            bool separateRow = tools.ActualWidth > 0 && pane.ActualWidth < tools.ActualWidth + 132;
            Grid.SetRow(tools, separateRow ? 1 : 0);
            tools.Margin = new Thickness(0, 0, separateRow ? 0 : 28, 0);
            title.Margin = new Thickness(0, 0, 28 + (separateRow ? 0 : tools.ActualWidth), 0);
        }

        private void ToggleAutoDock(object sender, RoutedEventArgs e)
        {
            var pane = panes.Single(p => p.View == ((Button)sender).TemplatedParent);
            pane.Layout.DisableAutoDock = !pane.Layout.DisableAutoDock;
            UpdateAutoDock(pane);
        }

        private static void UpdateAutoDock(Pane pane)
        {
            if (pane.View.Template.FindName("AutoDock", pane.View) is not Button button ||
                button.Content is not MaterialDesignThemes.Wpf.PackIcon icon) return;
            icon.Kind = pane.Layout.DisableAutoDock ? MaterialDesignThemes.Wpf.PackIconKind.PinOff
                : MaterialDesignThemes.Wpf.PackIconKind.Pin;
            button.ToolTip = pane.Layout.DisableAutoDock ? "Auto-docking off · click to enable"
                : "Auto-docking on · click to disable";
        }

        private void PaneHeader_MouseDown(object sender, MouseButtonEventArgs e)
        {
            var header = (FrameworkElement)sender;
            dragOrigin = e.GetPosition(header);
            header.CaptureMouse();
            e.Handled = true;
        }

        private void PaneHeader_MouseUp(object sender, MouseButtonEventArgs e)
        {
            ((FrameworkElement)sender).ReleaseMouseCapture();
        }

        private void PaneHeader_MouseMove(object sender, MouseEventArgs e)
        {
            var header = (FrameworkElement)sender;
            if (!header.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed || dragging != null)
                return;
            var delta = e.GetPosition(header) - dragOrigin;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            var pane = panes.Single(p => p.View == header.TemplatedParent || p.FloatingWindow == header.TemplatedParent);
            header.ReleaseMouseCapture();
            if (pane.Layout.DisableAutoDock && pane.FloatingWindow is { } floating)
            {
                floating.DragMove();
                return;
            }
            FrameworkElement surface = pane.FloatingWindow is { } host ? host : pane.View;
            var offset = header.TranslatePoint(dragOrigin, surface);
            var size = surface.RenderSize;
            bool cancelled = false;
            void CheckCancel(object sender, QueryContinueDragEventArgs args) => cancelled = args.EscapePressed;
            header.QueryContinueDrag += CheckCancel;
            dragging = pane;
            destination = null;
            if (!pane.Layout.DisableAutoDock) DockPreview.Visibility = Visibility.Visible;
            try
            {
                DragDrop.DoDragDrop(header, new DataObject("DatEditor.Pane", pane.View.Name), DragDropEffects.Move);
            }
            finally
            {
                header.QueryContinueDrag -= CheckCancel;
                dragging = null;
                highlightedArea = null;
                DockPreview.Visibility = Visibility.Collapsed;
            }
            if (cancelled)
                return;
            if (destination is { } target)
            {
                DockPane(pane, target);
                return;
            }

            var cursor = Forms.Cursor.Position;
            var pixel = new Point(cursor.X, cursor.Y);
            var location = PresentationSource.FromVisual(this)!.CompositionTarget.TransformFromDevice.Transform(pixel) - (Vector)offset;
            if (pane.FloatingWindow is { } window)
                PositionWindow(window, new Rect(location, size));
            else
            {
                FloatPane(pane, new Rect(location, size));
                BuildWorkspace();
            }
        }

        private void DockPreview_DragLeave(object sender, DragEventArgs e)
        {
            highlightedArea = null;
            DockHighlight.Visibility = Visibility.Collapsed;
        }

        private void DockPreview_DragOver(object sender, DragEventArgs e)
        {
            if (dragging == null)
                return;
            var rect = GetDockTarget(e.GetPosition(Workspace)).Highlight;
            if (highlightedArea != rect)
            {
                highlightedArea = rect;
                Canvas.SetLeft(DockHighlight, rect.Left);
                Canvas.SetTop(DockHighlight, rect.Top);
                DockHighlight.Width = rect.Width;
                DockHighlight.Height = rect.Height;
                DockHighlight.Visibility = Visibility.Visible;
            }
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }

        private void DockPreview_Drop(object sender, DragEventArgs e)
        {
            if (dragging == null)
                return;
            destination = GetDockTarget(e.GetPosition(Workspace));
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }

        private DockTarget GetDockTarget(Point point)
        {
            var docked = panes.Where(p => p.Docked).ToArray();
            if (docked.Length == 0)
                return new DockTarget(dragging!, Dock.Left, new Rect(Workspace.RenderSize));

            var anchor = docked.MinBy(p =>
            {
                var local = Workspace.TranslatePoint(point, p.View);
                var nearest = new Point(Math.Clamp(local.X, 0, p.View.ActualWidth),
                                        Math.Clamp(local.Y, 0, p.View.ActualHeight));
                return (local - nearest).LengthSquared;
            })!;
            var view = anchor.View;
            var rect = new Rect(view.TranslatePoint(new Point(), Workspace), view.RenderSize);
            if (anchor == dragging)
                return new DockTarget(anchor, Dock.Left, rect);

            double x = (point.X - rect.Left) / rect.Width;
            double y = (point.Y - rect.Top) / rect.Height;
            if (Math.Abs(x - 0.5) >= Math.Abs(y - 0.5))
            {
                var column = (Grid)view.Parent;
                rect = new Rect(column.TranslatePoint(new Point(), Workspace), column.RenderSize);
                rect.Width /= 2;
                if (x >= 0.5)
                    rect.X += rect.Width;
                return new DockTarget(anchor, x < 0.5 ? Dock.Left : Dock.Right, rect);
            }
            rect.Height /= 2;
            if (y >= 0.5)
                rect.Y += rect.Height;
            return new DockTarget(anchor, y < 0.5 ? Dock.Top : Dock.Bottom, rect);
        }

        private void DockPane(Pane pane, DockTarget target)
        {
            if (pane.FloatingWindow is { } window)
            {
                window.Close();
                pane.Layout.Hidden = false;
                pane.Menu.IsChecked = true;
                pane.Layout.FloatingBounds = null;
            }
            if (pane != target.Anchor)
            {
                var anchor = target.Anchor.Layout;
                var others = panes.Where(p => p != pane).Select(p => p.Layout).ToArray();
                if (target.Side is Dock.Left or Dock.Right)
                {
                    int column = anchor.Column + (target.Side == Dock.Right ? 1 : 0);
                    foreach (var other in others.Where(p => p.Column >= column))
                        other.Column++;
                    pane.Layout.Column = column;
                    pane.Layout.Row = 0;
                }
                else
                {
                    int row = anchor.Row + (target.Side == Dock.Bottom ? 1 : 0);
                    foreach (var other in others.Where(p => p.Column == anchor.Column && p.Row >= row))
                        other.Row++;
                    pane.Layout.Column = anchor.Column;
                    pane.Layout.Width = anchor.Width;
                    pane.Layout.Row = row;
                }
                int columnIndex = 0;
                foreach (var group in panes.GroupBy(p => p.Layout.Column).OrderBy(g => g.Key))
                {
                    int row = 0;
                    foreach (var item in group.OrderBy(p => p.Layout.Row))
                    {
                        item.Layout.Column = columnIndex;
                        item.Layout.Row = row++;
                        item.Layout.Height = 1;
                    }
                    columnIndex++;
                }
            }
            BuildWorkspace();
        }
    }
}
