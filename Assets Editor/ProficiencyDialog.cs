using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using static Assets_Editor.ProficiencyClientData;

namespace Assets_Editor;

internal sealed class ProficiencyDialog : Window
{
    private readonly StackPanel fields = new();
    private readonly Dictionary<string, Control> inputs = new();
    private readonly JObject record;
    private readonly ObjectThumbnails missilePreviews = new();
    private DatEditor? editor;
    private sealed record MissileOption(ShowList Preview) : Option(Preview.Id, Preview.Name);

    private ProficiencyDialog(FrameworkElement parent, JObject record, string title)
    {
        this.record = record;
        Closed += (_, _) => missilePreviews.Clear();
        Owner = GetWindow(parent);
        Style = (Style)parent.FindResource("MaterialDesignWindow");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Title = title;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        var panel = new StackPanel { Margin = new Thickness(16) };
        Content = panel;
        panel.Children.Add(fields);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(buttons);
        var save = new Button { Content = "Apply", IsDefault = true, Margin = new Thickness(0, 10, 8, 0) };
        save.Click += (_, _) => Save();
        buttons.Children.Add(save);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 10, 0, 0) });
    }

    private void AddField(string key, string fallback = "0")
    {
        var line = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        line.Children.Add(new TextBlock { Text = key, Width = 130, VerticalAlignment = VerticalAlignment.Center });
        string value = record[key] is JValue token
            ? token.ToString(CultureInfo.InvariantCulture)
            : fallback;
        var choices = key switch
        {
            "SkillId" => Skills,
            "DamageType" or "ElementId" => Elements,
            "AugmentType" => Augments,
            "SpellId" => Spells,
            "BestiaryId" or "BestiaryName" => Bestiary,
            "MissileId" => MissileChoices(),
            _ => null
        };
        Control field = choices == null ? new TextBox { Text = value } : CreateChoice(key, value, choices);
        inputs.Add(key, field);
        if (key == "MissileId")
        {
            var preview = new Image { Width = 48, Height = 48, Margin = new Thickness(0, 0, 8, 0) };
            var combo = (ComboBox)field;
            void UpdatePreview()
            {
                var match = choices!.OfType<MissileOption>().FirstOrDefault(option =>
                    option.Label == combo.Text || option.Id.ToString() == combo.Text.Trim());
                preview.DataContext = match?.Preview;
            }
            preview.SetBinding(Image.SourceProperty, nameof(ShowList.Image));
            combo.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                new TextChangedEventHandler((_, _) => UpdatePreview()));
            UpdatePreview();
            System.Windows.Media.RenderOptions.SetBitmapScalingMode(preview, System.Windows.Media.BitmapScalingMode.NearestNeighbor);
            line.Children.Add(preview);
        }
        line.Children.Add(field);
        fields.Children.Add(line);
    }

    private Option[] MissileChoices()
    {
        var choices = new List<Option>();
        foreach (var missile in MainWindow.appearances.Missile.Where(m => m.FrameGroup.Count > 0))
        {
            var row = new ShowList { Id = missile.Id, Name = missile.Name };
            choices.Add(new MissileOption(row));
            editor!.LoadAppearanceThumbnail(missilePreviews, row, missile.FrameGroup[0], 3);
        }
        return choices.ToArray();
    }

    private ComboBox CreateChoice(string key, string value, Option[] choices)
    {
        bool byName = key == "BestiaryName";
        var sorted = choices.OrderBy(option => option.Id).ToArray();
        var combo = new ComboBox
        {
            IsEditable = true,
            IsTextSearchEnabled = false,
            ItemsSource = sorted,
            DisplayMemberPath = byName ? nameof(Option.Name) : nameof(Option.Label),
            MaxDropDownHeight = 330,
            ToolTip = byName ? "Select a category or enter a custom name" : "Select an entry or enter a custom ID"
        };
        var current = sorted.FirstOrDefault(option => (byName ? option.Name : option.Id.ToString()) == value);
        if (key == "MissileId")
        {
            combo.DisplayMemberPath = "";
            combo.ItemTemplate = (DataTemplate)FindResource("MissileTemplate");
            System.Windows.Controls.TextSearch.SetTextPath(combo, nameof(Option.Label));
        }
        combo.SelectedItem = current;
        combo.Text = current == null || byName ? value : current.Label;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not Option selected)
                return;
            combo.Text = byName ? selected.Name : selected.Label;
            if (key is "BestiaryId" or "BestiaryName")
            {
                var other = (ComboBox)inputs[byName ? "BestiaryId" : "BestiaryName"];
                other.SelectedItem = selected;
                other.Text = byName ? selected.Label : selected.Name;
            }
        };
        return combo;
    }

    private static string FieldValue(Control field)
    {
        if (field is TextBox box)
            return box.Text.Trim();
        var combo = (ComboBox)field;
        string text = combo.Text.Trim();
        if (combo.DisplayMemberPath == nameof(Option.Name))
            return text;
        var option = ((Option[])combo.ItemsSource).FirstOrDefault(entry => entry.Label == text);
        return option?.Id.ToString() ?? text;
    }

    internal static bool EditRecord(FrameworkElement parent, JObject record, IEnumerable<long>? existing)
    {
        var dialog = new ProficiencyDialog(parent, record, "Proficiency");
        dialog.AddField("ProficiencyId");
        ((TextBox)dialog.inputs["ProficiencyId"]).IsReadOnly = existing == null;
        dialog.AddField("Name");
        dialog.AddField("Version");
        dialog.existing = existing;
        return dialog.ShowDialog() == true;
    }

    private IEnumerable<long>? existing;
    private ComboBox? types;

    internal static bool EditPerk(FrameworkElement parent, DatEditor editor, JObject perk)
    {
        var dialog = new ProficiencyDialog(parent, perk, "Perk") { editor = editor };
        dialog.Resources["MissileTemplate"] = parent.FindResource("MissileTemplate");
        var types = new ComboBox
        {
            ItemsSource = PerkNames.Select((name, i) => $"{i}  {name}"),
            SelectedIndex = perk.Value<int>("Type")
        };
        dialog.types = types;
        dialog.fields.Children.Add(types);
        types.SelectionChanged += (_, _) => dialog.SetFields();
        dialog.SetFields();
        return dialog.ShowDialog() == true;
    }

    private void SetFields()
    {
        missilePreviews.Clear();
        while (fields.Children.Count > 1)
            fields.Children.RemoveAt(1);
        inputs.Clear();
        int type = types!.SelectedIndex;
        if (type != 32)
            AddField("Value", "1");
        foreach (var key in type switch
        {
            3 or 25 or 26 or 27 => new[] { "SkillId" },
            4 => ["DamageType"],
            5 => ["SpellId", "AugmentType"],
            6 => ["BestiaryId", "BestiaryName"],
            9 or 13 or 31 => ["ElementId"],
            22 => ["Range"],
            32 => ["ElementId", "MissileId", "Multiplier", "Probability"],
            _ => Array.Empty<string>()
        })
            AddField(key, key == "BestiaryName" ? "" : "0");
    }

    private void Save()
    {
        var updated = (JObject)record.DeepClone();
        if (types != null)
        {
            if (types.SelectedIndex < 0)
            {
                MessageBox.Show(this, "Choose a perk type.");
                return;
            }
            if (types.SelectedIndex != record.Value<int>("Type"))
                updated.RemoveAll();
            updated["Type"] = types.SelectedIndex;
        }
        foreach (var (key, field) in inputs)
        {
            string value = FieldValue(field);
            if (key is "Name" or "BestiaryName" && value.Length > 0)
                updated[key] = value;
            else if (key == "Value" && int.TryParse(value, out int amount))
                updated[key] = amount;
            else if (key is "Value" or "Multiplier" or "Probability" &&
                     double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
                updated[key] = number;
            else if (key is not ("Name" or "BestiaryName" or "Value" or "Multiplier" or "Probability") &&
                     int.TryParse(value, out int id) && id >= 0)
                updated[key] = id;
            else
            {
                MessageBox.Show(this, $"Invalid {key}. Use a decimal point for fractional values.");
                field.Focus();
                return;
            }
        }
        if (existing?.Contains(updated.Value<int>("ProficiencyId")) == true)
        {
            MessageBox.Show(this, "This proficiency ID is already in use.");
            return;
        }
        record.ReplaceAll(updated.Properties().ToArray());
        DialogResult = true;
    }
}
