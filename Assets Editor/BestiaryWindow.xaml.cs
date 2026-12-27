using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Assets_Editor.StaticAssets;

namespace Assets_Editor;

public partial class BestiaryWindow : Window
{
    private sealed record Entry(Creature Value, bool Boss)
    {
        public uint Id => Value.Id;
        public string Name => Value.Name;
    }

    private sealed record Swatch(int Index, Brush Brush);
    private readonly DatEditor editor;
    private readonly BestiaryData data;
    private readonly ObjectThumbnails thumbnails = new();
    private readonly ShowList preview = new();
    private readonly List<Entry> entries;
    private Entry? selected;
    private Outfit outfit = new();
    private bool updating;
    internal bool Modified { get; private set; }

    internal BestiaryWindow(DatEditor editor, BestiaryData data)
    {
        this.editor = editor;
        this.data = data;
        Owner = editor;
        entries = data.Monsters.Select(c => new Entry(c, false)).Concat(data.Bosses.Select(c => new Entry(c, true))).ToList();
        InitializeComponent();
        Closed += (_, _) => thumbnails.Clear();
        Sprite.DataContext = preview;
        Sprite.SetBinding(Image.SourceProperty, nameof(ShowList.Image));
        var colors = Enumerable.Range(0, 133).Select(index =>
        {
            var color = Utils.GetOutfitColor(index);
            return new Swatch(index, new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)));
        }).ToArray();
        foreach (var picker in Palette.Children.OfType<ComboBox>())
        {
            picker.ItemsSource = colors;
            picker.ItemTemplate = (DataTemplate)FindResource("OutfitColor");
            picker.SelectionChanged += OutfitChanged;
        }
        Filter(entries.OrderBy(entry => entry.Id).FirstOrDefault());
    }

    private void Filter(Entry? target)
    {
        string text = Search.Text.Trim();
        var matches = entries.Where(entry => entry.Id.ToString().Contains(text) ||
            entry.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).OrderBy(entry => entry.Id).ToList();
        updating = true;
        Creatures.ItemsSource = matches;
        Creatures.SelectedItem = matches.Contains(target!) ? target : matches.FirstOrDefault();
        updating = false;
        ShowCreature((Entry?)Creatures.SelectedItem);
        if (Creatures.SelectedItem != null)
            Creatures.ScrollIntoView(Creatures.SelectedItem);
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (updating)
            return;
        if (Apply())
            Filter(selected);
        else
        {
            updating = true;
            Search.Text = "";
            updating = false;
        }
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating)
            return;
        var target = (Entry?)Creatures.SelectedItem;
        var previous = selected;
        if (!Apply())
        {
            updating = true;
            Creatures.SelectedItem = selected;
            updating = false;
            return;
        }
        if (previous != selected)
            Filter(target);
        else
            ShowCreature(target);
    }

    private void ShowCreature(Entry? entry)
    {
        selected = entry;
        Form.IsEnabled = Delete.IsEnabled = entry != null;
        updating = true;
        var creature = entry?.Value ?? new Creature();
        RaceId.Text = creature.HasId ? creature.Id.ToString() : "";
        CreatureName.Text = creature.Name;
        Boss.IsChecked = entry?.Boss == true;
        Difficulty.Text = !Boss.IsChecked.Value && creature.HasField4 ? creature.Field4.ToString() : "0";
        BossFlag.Text = Boss.IsChecked.Value && creature.HasField4 ? creature.Field4.ToString() : "0";
        Occurrence.Text = creature.HasOccurrence ? creature.Occurrence.ToString() : "0";
        Field6.Text = creature.HasField6 ? creature.Field6.ToString() : "1";
        Field7.Text = creature.HasField7 ? creature.Field7.ToString() : "0";
        BossChanged(this, new RoutedEventArgs());
        outfit = creature.Outfit?.Clone() ?? new Outfit();
        ShowOutfit();
        updating = false;
    }

    private void BossChanged(object sender, RoutedEventArgs e)
    {
        Parameters.Visibility = Boss.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        BossFlag.Visibility = Boss.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowOutfit()
    {
        var colors = outfit.Colors ?? new OutfitColors();
        Head.SelectedIndex = (int)colors.Head;
        Body.SelectedIndex = (int)colors.Body;
        Legs.SelectedIndex = (int)colors.Legs;
        Feet.SelectedIndex = (int)colors.Feet;
        Addon1.IsChecked = (outfit.Addons & 1) != 0;
        Addon2.IsChecked = (outfit.Addons & 2) != 0;
        Palette.IsEnabled = Addons.IsEnabled = outfit.HasLookType && !outfit.HasItemId;
        LookId.Text = outfit.HasItemId ? $"Item {outfit.ItemId}" : outfit.HasLookType ? $"Outfit {outfit.LookType}" : "Choose outfit";
        editor.PreviewCreature(preview, thumbnails, outfit);
    }

    private void OutfitChanged(object sender, RoutedEventArgs e)
    {
        if (updating || outfit.HasItemId || !outfit.HasLookType)
            return;
        outfit.Colors ??= new OutfitColors();
        if (Head.SelectedIndex >= 0) outfit.Colors.Head = (uint)Head.SelectedIndex;
        if (Body.SelectedIndex >= 0) outfit.Colors.Body = (uint)Body.SelectedIndex;
        if (Legs.SelectedIndex >= 0) outfit.Colors.Legs = (uint)Legs.SelectedIndex;
        if (Feet.SelectedIndex >= 0) outfit.Colors.Feet = (uint)Feet.SelectedIndex;
        outfit.Addons = (Addon1.IsChecked == true ? 1u : 0u) | (Addon2.IsChecked == true ? 2u : 0u);
        editor.PreviewCreature(preview, thumbnails, outfit);
    }

    private void ChooseOutfit(object sender, RoutedEventArgs e)
    {
        var picker = new BestiaryOutfitPicker(this, editor, outfit);
        if (picker.ShowDialog() != true)
            return;
        if (picker.IsItem)
            outfit = new Outfit { ItemId = picker.SelectedId };
        else
        {
            if (outfit.HasItemId || !outfit.HasLookType)
                outfit = new Outfit { Colors = new OutfitColors(), Addons = 0 };
            outfit.LookType = picker.SelectedId;
        }
        updating = true;
        ShowOutfit();
        updating = false;
    }

    private bool Apply()
    {
        if (selected == null)
            return true;
        bool boss = Boss.IsChecked == true;
        if (!uint.TryParse(RaceId.Text, out uint id) || entries.Any(row => row != selected && row.Id == id))
            return Invalid(RaceId, "Enter a unique creature ID.");
        if (string.IsNullOrWhiteSpace(CreatureName.Text))
            return Invalid(CreatureName, "Enter a creature name.");
        if (!outfit.HasLookType && !outfit.HasItemId)
            return Invalid(Preview, "Choose an outfit or an item.");

        var updated = selected.Value.Clone();
        updated.Id = id;
        updated.Name = CreatureName.Text;
        updated.Outfit = outfit.Clone();
        var number = boss ? BossFlag : Difficulty;
        if (!uint.TryParse(number.Text, out uint field4))
            return Invalid(number, "Enter a non-negative integer.");
        if (selected.Boss != boss || updated.HasField4 || field4 != 0)
            updated.Field4 = field4;
        if (boss)
        {
            updated.ClearOccurrence();
            updated.ClearField6();
            updated.ClearField7();
        }
        else
        {
            if (!uint.TryParse(Occurrence.Text, out uint occurrence))
                return Invalid(Occurrence, "Enter a non-negative integer.");
            if (!uint.TryParse(Field6.Text, out uint six))
                return Invalid(Field6, "Enter a non-negative integer.");
            if (!uint.TryParse(Field7.Text, out uint seven))
                return Invalid(Field7, "Enter a non-negative integer.");
            if (updated.HasOccurrence || occurrence != 0 || selected.Boss) updated.Occurrence = occurrence;
            if (updated.HasField6 || six != 1 || selected.Boss) updated.Field6 = six;
            if (updated.HasField7 || seven != 0 || selected.Boss) updated.Field7 = seven;
        }
        if (updated.Equals(selected.Value) && boss == selected.Boss)
            return true;
        data.Replace(selected.Value, updated, boss);
        var replacement = new Entry(updated, boss);
        entries[entries.IndexOf(selected)] = replacement;
        selected = replacement;
        Modified = true;
        return true;
    }

    private bool Invalid(Control field, string message)
    {
        MessageBox.Show(this, message, Title);
        field.Focus();
        return false;
    }

    private void NewCreature(object sender, RoutedEventArgs e)
    {
        if (!Apply())
            return;
        uint id = 1;
        var ids = entries.Select(entry => entry.Id).ToHashSet();
        while (ids.Contains(id))
            id++;
        var creature = new Creature { Id = id, Field4 = 0, Occurrence = 0, Field6 = 1, Field7 = 0 };
        var row = new Entry(creature, false);
        entries.Add(row);
        data.Monsters.Add(creature);
        Modified = true;
        updating = true;
        Search.Text = "";
        updating = false;
        Filter(row);
        CreatureName.Focus();
    }

    private void DeleteCreature(object sender, RoutedEventArgs e)
    {
        if (selected == null || MessageBox.Show(this, $"Delete {selected.Name}?", Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            return;
        if (selected.Boss)
            data.Bosses.Remove(selected.Value);
        else
            data.Monsters.Remove(selected.Value);
        entries.Remove(selected);
        Modified = true;
        Filter(null);
    }

    private void SaveClicked(object sender, RoutedEventArgs e)
    {
        if (Apply())
            DialogResult = true;
    }
}
