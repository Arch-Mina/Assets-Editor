// Run on Windows with dotnet run --project tests/ThemeCheck
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using Tibia.Protobuf.Appearances;
using Assets_Editor;
using MaterialDesignThemes.Wpf;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xceed.Wpf.Toolkit;

internal static class Program
{
    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    [STAThread]
    private static void Main()
    {
        var app = new App();
        app.InitializeComponent();
        var settings = JsonConvert.DeserializeObject<MainWindow.Settings>("""{"DarkMode":true}""");
        var library = new ThemeLibrary(settings);
        Check(library.Selected.Name == "Dark", "Old dark mode preference");
        Check(library.Themes.Take(2).All(t => t.ToJson()["colors"] == null), "Compact base themes");
        CheckPresets(library);

        var json = JObject.Parse("""
            {"name":"Dark", "base":"dark", "futureField":17, "colors":{
              "primary":"#009966", "Surface":"#112233", "Divider":"#8000ff00",
              "Toolbar":["bad type"], "Text":{"type":"image"}, "Removed":"#5599aa", "Muted":"#oops"
            }}
            """);
        var custom = EditorTheme.FromJson(json, "Custom", out int skipped);
        Check(skipped == 4 && custom.Dark, "Partial import");
        Check(custom.Get(ThemeColor.Text) == library.Selected.Get(ThemeColor.Text), "Invalid type fallback");
        Check(custom.Get(ThemeColor.Divider).A == 128, "Alpha preserved");
        Check(custom.ToJson()["colors"].Count() == 3, "Only valid overrides exported");
        Check(custom.Get(ThemeColor.Waveform) == Colors.LightSeaGreen && custom.Get(ThemeColor.TrackBorder) == Colors.Teal,
            "Older theme inherits original track colors");
        custom.Set(ThemeColor.Waveform, Colors.Coral);
        custom.Set(ThemeColor.TrackBorder, Colors.DarkRed);
        library.Add(custom);
        Check(custom.Name == "Dark (2)", "Built-in protected on import");
        library.Save(settings, custom);
        var reloaded = new ThemeLibrary(JsonConvert.DeserializeObject<MainWindow.Settings>(
            JsonConvert.SerializeObject(settings)));
        Check(JToken.DeepEquals(reloaded.Selected.ToJson(), custom.ToJson()), "Settings round trip");

        var unknown = EditorTheme.FromJson(JObject.Parse("""{"name":0,"base":{},"colors":42}"""), "Fallback", out _);
        Check(!unknown.Dark && unknown.Name == "Fallback", "Invalid metadata fallback");
        Check(new ThemeLibrary(new MainWindow.Settings { ActiveTheme = "Missing" }).Selected.Name == "Light",
            "Missing active theme");

        library.Selected.Apply();
        var window = new Window { Style = (Style)app.FindResource("EditorWindow") };
        var input = new IntegerUpDown();
        window.Content = input;
        input.ApplyTemplate();
        var studio = new SpriteCanvasEditor();
        var studioWindow = new Window { Content = studio };
        var ruler = (Border)((FrameworkElement)studio.FindName("TopRuler")).Parent;
        Check(((SolidColorBrush)input.Background).Color == library.Selected.Get(ThemeColor.Surface),
            "Initial numeric input");
        Check(((SolidColorBrush)ruler.Background).Color == library.Selected.Get(ThemeColor.Toolbar),
            "Dark Studio ruler");
        var palette = new PaletteHelper();
        var original = palette.GetTheme();
        var surface = original.CardBackground;
        custom.Apply();
        Check(palette.GetTheme().PrimaryMid.Color == Color.FromRgb(0, 153, 102), "Custom primary color");
        Check(((SolidColorBrush)input.Background).Color == Color.FromRgb(17, 34, 51), "Open numeric input");
        library.Selected.Apply();
        Check(((SolidColorBrush)input.Background).Color == surface, "Restored base surface");
        library.Themes[0].Apply();
        Check(!EditorTheme.IsDark && palette.GetTheme().Body != original.Body, "Switch back to light");
        Check(((SolidColorBrush)ruler.Background).Color == library.Themes[0].Get(ThemeColor.Toolbar),
            "Existing Studio ruler follows theme");
        custom.Set(ThemeColor.Surface, null);
        Check(custom.ToJson()["colors"]["Surface"] == null, "Reset removes override");
        CheckEditorControls(library);
        CheckTitleBars(library);
        Console.WriteLine("Theme checks passed.");
    }

    private static void CheckPresets(ThemeLibrary library)
    {
        var settings = new MainWindow.Settings();
        Check(library.Themes.Count >= 7 && library.Themes.All(t => t.IsBuiltIn), "Built-in palette list");
        foreach (var preset in library.Themes.Skip(2))
        {
            library.Save(settings, preset);
            var selected = new ThemeLibrary(settings).Selected;
            Check(selected.Name == preset.Name && !settings.CustomThemes.HasValues, "Save preset by name");
            var copy = EditorTheme.FromJson(selected.ToJson(), "Copy", out int skipped);
            Check(!copy.IsBuiltIn && skipped == 0 && copy.Dark == preset.Dark &&
                Enum.GetValues<ThemeColor>().All(role => copy.Get(role) == preset.Get(role)), "Editable preset copy");
        }

        settings.ActiveTheme = "Midnight";
        settings.CustomThemes = JArray.Parse("""[{"name":"Midnight","base":"Light"}]""");
        var previous = new ThemeLibrary(settings);
        Check(!previous.Selected.IsBuiltIn && previous.Selected.Name == "Midnight (2)", "Keep existing custom theme selected");
        previous.Save(settings, previous.Selected);
        Check(!new ThemeLibrary(settings).Selected.IsBuiltIn, "Reload renamed custom theme");
    }

    private static void CheckTitleBars(ThemeLibrary library)
    {
        var window = new Window { Style = (Style)Application.Current.FindResource("EditorWindow"), Title = "Test" };
        window.ApplyTemplate();
        var caption = (DockPanel)window.Template.FindName("Caption", window);
        var title = (TextBlock)window.Template.FindName("CaptionText", window);
        var maximize = (Button)window.Template.FindName("Maximize", window);
        Check(title.Text == window.Title && window.Icon != null, "Title and icon");
        window.ResizeMode = ResizeMode.NoResize;
        Check(maximize.Visibility == Visibility.Collapsed, "Dialog buttons");
        window.ResizeMode = ResizeMode.CanResize;
        Check(maximize.Visibility == Visibility.Visible, "Resizable window");
        var custom = new EditorTheme("Caption", true);
        custom.Set(ThemeColor.Toolbar, Colors.DarkBlue);
        custom.Set(ThemeColor.Text, Colors.Pink);
        foreach (var theme in library.Themes.Append(custom))
        {
            theme.Apply();
            Check(ColorOf(caption.Background) == theme.Get(ThemeColor.Toolbar), "Title bar background");
            Check(ColorOf(title.Foreground) == theme.Get(ThemeColor.Text), "Title bar text");
            Check(ColorOf(maximize.Foreground) == theme.Get(ThemeColor.Text), "Title bar button");
        }
    }

    private static void CheckTileRecovery(DatEditor dat, ThemeLibrary library)
    {
        var image = new DrawingImage(new GeometryDrawing(Brushes.Magenta, null,
            new RectangleGeometry(new Rect(0, 0, 32, 32))));
        var list = new AssetListView
        {
            Style = (Style)dat.FindResource(typeof(ListView)),
            ItemsPanel = (ItemsPanelTemplate)dat.FindResource("TilePanel"),
            ItemContainerStyle = (Style)dat.FindResource("TileItem"),
            ItemTemplate = (DataTemplate)dat.FindResource("TileTemplate"),
            ItemsSource = Enumerable.Range(100, 2000).Select(i => new ShowList { Id = (uint)i, Image = image }).ToList(),
            SelectionMode = SelectionMode.Extended
        };
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var window = new Window { Content = list, Width = 480, Height = 350,
            ShowInTaskbar = false, ShowActivated = false, Left = -5000, Top = -5000 };
        window.Show();
        var thumbnails = new ObjectThumbnails();
        void Refresh()
        {
            list.UpdateLayout();
            thumbnails.Refresh(list, _ => { });
            list.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        Refresh();
        list.SelectRange(1, 2);
        var panel = Utils.FindVisualChild<AssetTilePanel>(list);
        var presenter = (ItemsPresenter)VisualTreeHelper.GetParent(panel);
        var point = new Point(32, 41);
        Check(VisualTreeHelper.HitTest(presenter, point) != null, "Initial tile");
        foreach (var theme in library.Themes.Take(2).Append(new EditorTheme("Tiles", true)))
        {
            theme.Apply();
            foreach (double offset in new[] { 0, 81, 82, panel.ExtentHeight, 1591 })
            {
                panel.SetVerticalOffset(offset);
                Refresh();
                Check(Utils.FindVisualChild<AssetTilePanel>(list) == panel, "Normal scrolling keeps the panel");
            }
        }

        static bool HasArtwork(ItemsPresenter target)
        {
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(target);
            var pixels = new int[64 * 64];
            bitmap.CopyPixels(pixels, 64 * 4, 0);
            return pixels.Contains(unchecked((int)0xffff00ff));
        }

        // Simulate the stuck WPF rendering guard seen in the live editor.
        var enter = typeof(Visual).GetMethod("Enter", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);
        Check((bool)enter.Invoke(presenter, null), "Enter presenter");
        list.Items.Refresh();
        panel.SetVerticalOffset(4100);
        list.UpdateLayout();
        Check(VisualTreeHelper.HitTest(presenter, point) == null, "Recycled tiles unreachable");
        Check(!HasArtwork(presenter), "Stuck presenter skips tile artwork");
        Refresh();
        var restored = Utils.FindVisualChild<AssetTilePanel>(list);
        var parent = (ItemsPresenter)VisualTreeHelper.GetParent(restored);
        Check(parent != presenter && VisualTreeHelper.HitTest(parent, point) != null, "Restored tile");
        Check(HasArtwork(parent), "Restored tile artwork");
        Check(restored.VerticalOffset == 4100 && list.SelectedIndex == 1 && list.SelectedItems.Count == 2,
            "Preserve scroll and selection");
        window.Close();
    }

    private static void CheckEditorControls(ThemeLibrary library)
    {
        Environment.CurrentDirectory = AppContext.BaseDirectory;
        MainWindow.appearances = new Appearances();
        MainWindow._assetsPath = Guid.NewGuid().ToString();
        var dat = new DatEditor(MainWindow.appearances);
        CheckTileRecovery(dat, library);
        var frame = (Grid)dat.FrameList.ItemTemplate.LoadContent();
        var frameWindow = new Window { Content = frame };
        var durations = frame.Children.OfType<IntegerUpDown>().ToArray();
        Check(durations.Length == 2, "Frame duration fields");

        // Keep chat off screen so its Loaded handler never starts the provider bridge.
        var chat = new AssetChat(dat);
        var label = new ChatLabel { Caption = "Mask 🟡 🔴 ✅" };
        var labelHost = new Grid();
        var labelWindow = new Window { Content = labelHost, Width = 260, Height = 100,
            ShowInTaskbar = false, Left = -5000, Top = -5000 };
        labelWindow.Show();
        foreach (var theme in library.Themes.Append(new EditorTheme("Chat", true)))
        {
            theme.Apply();
            for (int i = 0; i < 10; i++)
            {
                labelHost.Children.Add(label);
                label.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Check(label.Inlines.OfType<Emoji.Wpf.EmojiInline>().Count() == 3, "Emoji after docking");
                labelHost.Children.Clear();
                label.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
        }
        labelWindow.Close();
        var chatWindow = new Window { Content = chat };
        var run = new Run("Hello");
        chat.Scroll.Document.Blocks.Add(new Section(new Paragraph(run)));
        chat.Input.Text = "Testing";
        chat.Prompt.Text = "Instructions";

        // Lay out real cells independently of the collapsed flags tab.
        var grid = dat.A_FlagNPCData;
        ((Panel)grid.Parent).Children.Remove(grid);
        var host = new Border { Child = grid };
        var gridWindow = new Window { Content = host };
        grid.ItemsSource = new List<AppearanceFlagNPC> { new() { Name = "Merchant", BuyPrice = 42 } };

        void Layout()
        {
            host.InvalidateMeasure();
            host.InvalidateArrange();
            host.Measure(new Size(650, 200));
            host.Arrange(new Rect(0, 0, 650, 200));
        }

        var custom = new EditorTheme("Test", true);
        custom.Set(ThemeColor.Text, Colors.Pink);
        custom.Set(ThemeColor.Primary, Colors.DarkCyan);
        custom.Set(ThemeColor.Secondary, Colors.Orange);
        custom.Set(ThemeColor.Waveform, Colors.Coral);
        custom.Set(ThemeColor.TrackBorder, Colors.DarkRed);
        var lane = new SoundWindow.WaveRow();
        var soundWindow = new Window { Content = lane };
        lane.SetSamples([0, 0.5f, 1, 0], 1);
        lane.Position(0, 100);
        dat.ShowBoundingBox.IsChecked = true;
        custom.Set(ThemeColor.Surface, Colors.MidnightBlue);
        foreach (var theme in library.Themes.Append(custom))
        {
            theme.Apply();
            Layout();
            CheckTexture(dat, theme);
            CheckTrack(lane, theme);
            var text = theme.Get(ThemeColor.Text);
            var surface = theme.Get(ThemeColor.Surface);
            Control[] fields = [dat.A_FlagName, dat.A_FlagDescription, dat.PreviewGroup, dat.PreviewLayer,
                dat.PreviewFloor, .. durations, chat.Input, chat.Prompt];
            foreach (var field in fields)
            {
                Check(ColorOf(field.Background) == surface, field.Name + " background");
                Check(ColorOf(field.Foreground) == text, field.Name + " text");
            }
            Check(ColorOf(run.Foreground) == text, "Existing chat message");
            Check(ColorOf(chat.Input.Document.Foreground) == text && ColorOf(chat.Prompt.Document.Foreground) == text,
                "Chat input and custom instructions");
            var header = Descendants(grid).OfType<DataGridColumnHeader>().First(h => Equals(h.Content, "Name"));
            Check(ColorOf(header.Background) == theme.Get(ThemeColor.Toolbar) && ColorOf(header.Foreground) == text,
                "NPC header");
            grid.CurrentCell = new DataGridCellInfo(grid.Items[0], grid.Columns[0]);
            grid.SelectedItem = grid.Items[0];
            Layout();
            var cells = Descendants(grid).OfType<DataGridCell>().ToArray();
            Check(cells.Length >= 6 && cells.All(c => ColorOf(c.Foreground) == text), "NPC cell text");
            Check(cells.Any(c => c.IsSelected && ColorOf(c.Background) == theme.Get(ThemeColor.Selection)),
                "NPC selection");
            Check(grid.BeginEdit(), "Start NPC edit");
            Layout();
            var editor = (TextBox)grid.Columns[0].GetCellContent(grid.Items[0]);
            Check(ColorOf(editor.Foreground) == text && ColorOf(cells.Single(c => c.IsEditing).Background) == surface,
                "NPC cell editor");
            grid.CancelEdit();
            grid.CancelEdit(DataGridEditingUnit.Row);
            grid.CurrentCell = default;
            grid.UnselectAll();
        }
    }

    private static void CheckTexture(DatEditor dat, EditorTheme theme)
    {
        foreach (var field in new[] { dat.PreviewGroup, dat.PreviewLayer, dat.PreviewFloor })
        {
            var label = ((StackPanel)field.Parent).Children.OfType<Label>().Single();
            Check(ColorOf(label.Foreground) == theme.Get(ThemeColor.Text), field.Name + " label");
        }
        ToggleButton[] buttons = [dat.ShowTextureGrid, dat.ShowBoundingBox, dat.ShowBoundingSquare, dat.SprAllLayers,
            dat.SprCombineAddons, dat.SprBlendLayers, dat.RepeatTexture, dat.RepeatTextureCompact];
        foreach (var button in buttons)
        {
            button.ApplyTemplate();
            bool active = button.IsChecked == true;
            var expected = (Brush)dat.FindResource(active ? "PrimaryHueMidForegroundBrush" : "EditorAccent");
            Check(ColorOf(((PackIcon)button.Content).Foreground) == ColorOf(expected), button.Name + " icon");
            if (active) Check(ColorOf(button.Background) == theme.Get(ThemeColor.Primary), button.Name + " selection");
        }
    }

    private static void CheckTrack(SoundWindow.WaveRow lane, EditorTheme theme)
    {
        lane.Measure(new Size(100, 38));
        lane.Arrange(new Rect(0, 0, 100, 38));
        var drawing = VisualTreeHelper.GetDrawing(lane);
        var frame = (GeometryDrawing)drawing.Children[0];
        var wave = (GeometryDrawing)((DrawingGroup)drawing.Children[1]).Children[0];
        Check(ColorOf(frame.Pen.Brush) == theme.Get(ThemeColor.TrackBorder), "Track border");
        Check(ColorOf(wave.Pen.Brush) == theme.Get(ThemeColor.Waveform), "Track waveform");
    }

    private static Color ColorOf(Brush brush) => ((SolidColorBrush)brush).Color;

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
