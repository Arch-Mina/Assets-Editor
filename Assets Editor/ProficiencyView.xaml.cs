using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Catalog = Assets_Editor.MainWindow.Catalog;

namespace Assets_Editor;

public partial class ProficiencyView : UserControl
{
    private sealed record Row(long Id, string Name)
    {
        public string Label => $"{Id}  {Name}";
    }

    private readonly DatEditor editor;
    private readonly bool picker;
    private JArray records = [];
    private List<Row> rows = [];
    private Catalog? loaded;
    private bool initialized;
    private int level;
    private int perk;
    private int? preferredId;
    private readonly List<(Button Title, List<Image> Borders)> columns = [];
    internal bool EditRequested { get; private set; }
    private JObject? Current => records.OfType<JObject>().FirstOrDefault(r => r.Value<int>("ProficiencyId") == SelectedId);
    internal int? SelectedId => Records.SelectedItem is Row row ? (int)row.Id : null;

    internal ProficiencyView(DatEditor editor, bool picker)
    {
        this.editor = editor;
        this.picker = picker;
        InitializeComponent();
        EditorTools.Visibility = picker ? Visibility.Collapsed : Visibility.Visible;
        PickerTools.Visibility = picker ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            editor.ProficienciesChanged += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => editor.ProficienciesChanged -= Refresh;
    }

    internal void SelectId(int? id)
    {
        preferredId = id;
        if (Search.Text.Length > 0)
            Search.Text = "";
        else if (initialized)
            SelectRow(Records.Items.Cast<Row>());
        Refresh();
    }

    private void Refresh()
    {
        var entry = MainWindow.catalog.FirstOrDefault(c => c.Type == "proficiencies");
        if (initialized && entry == loaded)
        {
            RefreshItems();
            return;
        }

        try
        {
            records = DatEditor.LoadProficiencies();
            if (records.Any(r => r is not JObject || r["ProficiencyId"]?.Type != JTokenType.Integer ||
                r["Levels"] is not JArray levels || levels.Any(l => l is not JObject || l["Perks"] is not JArray perks ||
                perks.Any(p => p is not JObject || p["Type"]?.Type != JTokenType.Integer))))
                throw new InvalidDataException("Invalid proficiency data.");
            rows = records.Cast<JObject>().Select(r => new Row(r.Value<int>("ProficiencyId"), r.Value<string>("Name") ?? ""))
                .OrderBy(r => r.Id).ToList();
            if (rows.DistinctBy(r => r.Id).Count() != rows.Count)
                throw new InvalidDataException("Duplicate proficiency IDs.");
            loaded = entry;
            initialized = true;
            Filter();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                                    or InvalidCastException or OverflowException or FormatException)
        {
            initialized = false;
            records = [];
            rows = [];
            Filter();
            Heading.Text = ex.Message;
        }
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => Filter();

    private void Filter()
    {
        string search = Search.Text.Trim();
        var matches = rows.Where(r => r.Label.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        Records.SelectedItem = null;
        Records.ItemsSource = matches;
        SelectRow(matches);
    }

    private void SelectRow(IEnumerable<Row> matches)
    {
        Records.SelectedItem = matches.FirstOrDefault(r => r.Id == preferredId) ?? matches.FirstOrDefault();
        if (Records.SelectedItem != null)
            Records.ScrollIntoView(Records.SelectedItem);
        else
            Render();
    }

    private void RecordChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedId is not int id)
            return;
        if (preferredId != id)
        {
            preferredId = id;
            level = perk = 0;
        }
        Render();
    }

    private void RefreshItems()
    {
        var id = SelectedId;
        var items = MainWindow.appearances.Object.Where(item =>
            item.Flags?.Proficiency is { HasProficiencyId: true } flag && flag.ProficiencyId == id)
            .OrderBy(item => item.Id).Select(item => new Row(item.Id, item.Name)).ToList();
        Items.ItemsSource = items;
        ItemCount.Text = $"Items ({items.Count})";
    }

    private void Render()
    {
        RefreshItems();
        Levels.Children.Clear();
        columns.Clear();
        var record = Current;
        Heading.Text = record == null ? "" : $"{record["ProficiencyId"]}  {record["Name"]}   ·   v{record["Version"]}";
        Rename.IsEnabled = Delete.IsEnabled = AddLevel.IsEnabled = Edit.IsEnabled = Choose.IsEnabled = record != null;
        var levels = record?["Levels"] as JArray;
        RemoveLevel.IsEnabled = AddPerk.IsEnabled = levels?.Count > 0;
        EditPerk.IsEnabled = RemovePerk.IsEnabled = false;
        if (levels == null || levels.Count == 0)
            return;

        for (int i = 0; i < levels.Count; i++)
        {
            int index = i;
            var bonuses = levels[i]?["Perks"] as JArray ?? [];
            var column = new DockPanel { MinWidth = 82, Margin = new Thickness(1) };
            var title = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new Image { Source = ProficiencyIcons.Star, Width = 12, Margin = new Thickness(0, 0, 5, 0) },
                        new TextBlock { Text = $"{i + 1}" }
                    }
                },
                Foreground = Brushes.Gold
            };
            title.Click += (_, _) => SelectBonus(index, 0);
            DockPanel.SetDock(title, Dock.Top);
            column.Children.Add(title);
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            column.Children.Add(stack);
            Levels.Children.Add(column);

            var borders = new List<Image>();
            columns.Add((title, borders));
            for (int j = 0; j < bonuses.Count; j++)
            {
                int position = j;
                var bonus = (JObject)bonuses[j]!;
                var border = new Image();
                borders.Add(border);
                var button = new Button
                {
                    Height = 84,
                    Padding = new Thickness(0),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Content = ProficiencyIcons.Preview(bonus, border),
                    ToolTip = ProficiencyIcons.Description(bonus)
                };
                button.Click += (_, _) => SelectBonus(index, position);
                stack.Children.Add(button);
            }
        }
        SelectBonus(Math.Clamp(level, 0, columns.Count - 1), perk);
    }

    private void SelectBonus(int index, int position)
    {
        level = index;
        int count = columns[level].Borders.Count;
        perk = Math.Clamp(position, 0, Math.Max(0, count - 1));
        EditPerk.IsEnabled = RemovePerk.IsEnabled = count > 0;
        for (int i = 0; i < columns.Count; i++)
        {
            var (title, borders) = columns[i];
            title.Background = i == level ? Brushes.Teal : Brushes.DarkSlateGray;
            for (int j = 0; j < borders.Count; j++)
                borders[j].Source = ProficiencyIcons.Border(i == level && j == perk);
        }
    }

    private void ItemOpened(object sender, MouseButtonEventArgs e)
    {
        if (!picker && Items.SelectedItem is Row row && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(Items, source) is ListBoxItem)
            editor.OpenProficiencyItem((uint)row.Id);
    }

    private void ChooseRecord(object sender, RoutedEventArgs e) => Window.GetWindow(this).DialogResult = true;

    private void OpenEditor(object sender, RoutedEventArgs e)
    {
        EditRequested = true;
        Window.GetWindow(this).DialogResult = false;
    }

    private void Commit(JArray updated, string action, int? id)
    {
        try
        {
            preferredId = id;
            editor.SaveProficiencies(updated, action);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message);
        }
    }

    private void NewRecord(object sender, RoutedEventArgs e)
    {
        if (!initialized)
            return;
        int id = 1;
        while (rows.Any(r => r.Id == id))
            id++;
        var record = new JObject { ["ProficiencyId"] = id, ["Version"] = 1, ["Name"] = "", ["Levels"] = new JArray() };
        if (!ProficiencyDialog.EditRecord(this, record, rows.Select(r => r.Id)))
            return;
        var updated = (JArray)records.DeepClone();
        updated.Add(record);
        Search.Text = "";
        level = perk = 0;
        Commit(updated, "create proficiency", record.Value<int>("ProficiencyId"));
    }

    private void EditRecord(object sender, RoutedEventArgs e)
    {
        var updated = (JArray)records.DeepClone();
        var record = (JObject)updated[records.IndexOf(Current!)]!;
        if (ProficiencyDialog.EditRecord(this, record, null))
        {
            int? id = SelectedId;
            Search.Text = "";
            Commit(updated, "edit proficiency", id);
        }
    }

    private void DeleteRecord(object sender, RoutedEventArgs e)
    {
        RefreshItems();
        if (Items.Items.Count > 0)
        {
            MessageBox.Show(Window.GetWindow(this), "Remove the proficiency from its items before deleting it.");
            return;
        }
        if (MessageBox.Show(Window.GetWindow(this), $"Delete {Heading.Text}?", "Proficiency",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            return;
        var updated = (JArray)records.DeepClone();
        updated.RemoveAt(records.IndexOf(Current!));
        Commit(updated, "delete proficiency", null);
    }

    private void ChangeLevels(string action, Action<JArray> change)
    {
        var updated = (JArray)records.DeepClone();
        var record = (JObject)updated[records.IndexOf(Current!)]!;
        var levels = (JArray)(record["Levels"] ??= new JArray());
        change(levels);
        Commit(updated, action, SelectedId);
    }

    private void AddLevelClicked(object sender, RoutedEventArgs e) => ChangeLevels("add level", levels =>
    {
        level = levels.Count;
        perk = 0;
        levels.Add(new JObject { ["Perks"] = new JArray() });
    });

    private void RemoveLevelClicked(object sender, RoutedEventArgs e) =>
        ChangeLevels("remove level", levels => levels.RemoveAt(level));

    private void AddPerkClicked(object sender, RoutedEventArgs e) => ModifyPerk(true);
    private void EditPerkClicked(object sender, RoutedEventArgs e) => ModifyPerk(false);

    private void ModifyPerk(bool adding)
    {
        var bonus = adding ? new JObject { ["Type"] = 0, ["Value"] = 1 }
            : (JObject)Current!["Levels"]![level]!["Perks"]![perk]!.DeepClone();
        if (!ProficiencyDialog.EditPerk(this, editor, bonus))
            return;
        ChangeLevels(adding ? "add perk" : "edit perk", levels =>
        {
            var bonuses = (JArray)(levels[level]!["Perks"] ??= new JArray());
            if (adding)
            {
                perk = bonuses.Count;
                bonuses.Add(bonus);
            }
            else
                bonuses[perk] = bonus;
        });
    }

    private void RemovePerkClicked(object sender, RoutedEventArgs e) =>
        ChangeLevels("remove perk", levels => ((JArray)levels[level]!["Perks"]!).RemoveAt(perk));
}
