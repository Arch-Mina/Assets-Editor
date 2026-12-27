using Microsoft.Win32;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Assets_Editor;

public partial class ThemeManagerWindow : Window
{
    private const string Filter = "Editor theme (*.json)|*.json";
    private readonly ThemeLibrary library = new(MainWindow.SettingsList);
    private EditorTheme Current => (ThemeList.SelectedItem as ListBoxItem)?.Tag as EditorTheme;

    private sealed class ColorRow(EditorTheme theme, ThemeColor role)
    {
        public ThemeColor Role => role;
        public string Label => role == ThemeColor.TrackBorder ? "Track border" : role.ToString();
        public Color? Value
        {
            get => theme.Get(Role);
            set
            {
                if (theme.IsBuiltIn || value == Value) return;
                theme.Set(Role, value);
                theme.Apply();
            }
        }
    }

    public ThemeManagerWindow()
    {
        InitializeComponent();
        foreach (var theme in library.Themes) AddItem(theme);
        ThemeList.SelectedIndex = library.Themes.IndexOf(library.Selected);
    }

    private ListBoxItem AddItem(EditorTheme theme)
    {
        var item = new ListBoxItem { Content = theme.Name, Tag = theme };
        ThemeList.Items.Add(item);
        return item;
    }

    private void ThemeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Current == null)
        {
            // Ctrl-click can deselect the only active list item.
            if (e.RemovedItems.Count > 0) ThemeList.SelectedItem = e.RemovedItems[0];
            return;
        }
        ThemeName.IsReadOnly = Current.IsBuiltIn;
        BaseChoice.IsEnabled = DeleteButton.IsEnabled = Palette.IsEnabled = !Current.IsBuiltIn;
        ThemeName.Text = Current.Name;
        BaseChoice.SelectedIndex = Current.Dark ? 1 : 0;
        Hint.Text = Current.IsBuiltIn ? "Built-in theme. Create a copy to edit colors."
                                      : "Use the reset arrows to restore base colors.";
        Status.Text = "Cancel restores your previous theme.";
        Preview();
    }

    private void Preview()
    {
        Current.Apply();
        Palette.ItemsSource = Enum.GetValues<ThemeColor>().Select(role => new ColorRow(Current, role)).ToList();
    }

    private void Base_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Current == null || Current.IsBuiltIn || Current.Dark == (BaseChoice.SelectedIndex == 1)) return;
        Current.Dark = BaseChoice.SelectedIndex == 1;
        Preview();
    }

    private void Name_Changed(object sender, TextChangedEventArgs e)
    {
        if (Current == null || Current.IsBuiltIn) return;
        Current.Name = ThemeName.Text.Trim();
        ((ListBoxItem)ThemeList.SelectedItem).Content = Current.Name.Length == 0 ? "(unnamed)" : Current.Name;
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (Current.IsBuiltIn) return;
        Current.Set(((ColorRow)((Button)sender).DataContext).Role, null);
        Preview();
    }

    private void AddCopy(JObject json, string fallbackName)
    {
        var copy = EditorTheme.FromJson(json, fallbackName, out int skipped);
        library.Add(copy);
        ThemeList.SelectedItem = AddItem(copy);
        ThemeList.ScrollIntoView(ThemeList.SelectedItem);
        ThemeName.Focus();
        ThemeName.SelectAll();
        if (skipped > 0) Status.Text = $"Skipped {skipped} unsupported color entries. Base colors fill any gaps.";
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        var json = Current.ToJson();
        json["name"] = $"{Current.Name} copy";
        AddCopy(json, "Custom");
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Current.IsBuiltIn) return;
        var item = ThemeList.SelectedItem;
        library.Themes.Remove(Current);
        ThemeList.SelectedIndex = Current.Dark ? 1 : 0;
        ThemeList.Items.Remove(item);
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Filter };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var json = JObject.Parse(File.ReadAllText(dialog.FileName));
            AddCopy(json, Path.GetFileNameWithoutExtension(dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            MessageBox.Show(this, ex.Message, "Cannot import theme", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = Filter, DefaultExt = ".json",
            FileName = string.Join("_", Current.Name.Split(Path.GetInvalidFileNameChars())) + ".json"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, Current.ToJson().ToString(Formatting.Indented));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Cannot export theme", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        foreach (var theme in library.Themes.Where(t => !t.IsBuiltIn))
        {
            if (theme.Name.Length > 0 && !library.Themes.Any(t => t != theme && ThemeLibrary.Matches(t.Name, theme.Name)))
                continue;
            ThemeList.SelectedIndex = library.Themes.IndexOf(theme);
            Status.Text = "Give each theme a unique name.";
            ThemeName.Focus();
            return;
        }

        var settings = MainWindow.SettingsList;
        var previous = (settings.ActiveTheme, settings.DarkMode, settings.CustomThemes);
        library.Save(settings, Current);
        if (MainWindow.TrySaveEditorSettings())
            DialogResult = true;
        else
            (settings.ActiveTheme, settings.DarkMode, settings.CustomThemes) = previous;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DialogResult != true) new ThemeLibrary(MainWindow.SettingsList).Selected.Apply();
        base.OnClosed(e);
    }
}
