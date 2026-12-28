using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Google.Protobuf;
using Tibia.Protobuf.Appearances;
using Xceed.Wpf.Toolkit;
using MessageBox = System.Windows.MessageBox;

namespace Assets_Editor;

public partial class TemplateEditor : Window
{
    private readonly DatEditor editor;
    private readonly List<DatEditor.FlagField> fields = [];
    private readonly ObservableCollection<AppearanceFlagNPC> npcRows = [];
    private FlagTemplate? selected;

    public TemplateEditor(DatEditor editor)
    {
        InitializeComponent();
        this.editor = editor;
        Title = editor.IsModern ? "Template editor — Assets" : "Template editor — SPR/DAT";
        editor.TemplateSourceChanged += UpdateGenerateButton;
        Closed += (_, _) => editor.TemplateSourceChanged -= UpdateGenerateButton;
        UpdateGenerateButton(this, EventArgs.Empty);
        NpcTable.Visibility = editor.IsModern ? Visibility.Visible : Visibility.Collapsed;
        NpcTable.ItemsSource = npcRows;
        BuildFields();
        TemplateList.Items.Add("New template");
        foreach (var template in editor.Templates)
            TemplateList.Items.Add(template.Name);
        TemplateList.SelectedIndex = 0;
    }

    private void UpdateGenerateButton(object? sender, EventArgs e)
    {
        GenerateButton.IsEnabled = editor.CurrentObjectAppearance != null;
    }

    private void BuildFields()
    {
        StackPanel? group = null;
        CheckBox? wrap = null;
        CheckBox? unwrap = null;
        foreach (var field in editor.TemplateFields())
        {
            var source = field.Control;
            string key = source.Name;
            string label = Regex.Replace(key.Replace("A_Flag", ""), "(?<=[a-z])(?=[A-Z])", " ");
            if (source is System.Windows.Controls.Primitives.ToggleButton check)
            {
                var toggle = new CheckBox
                {
                    Name = key,
                    IsThreeState = true,
                    IsChecked = null,
                    Content = key.StartsWith("A_FlagProfession") ? $"Market · {check.Content}" :
                        key.StartsWith("A_FlagRestrictVoc") ? $"Restrict vocation · {check.Content}" : check.Content,
                    Margin = new Thickness(0, 3, 0, 3)
                };
                toggle.Loaded += editor.UpdateFlagCheckBox;
                toggle.Indeterminate += editor.UpdateFlagCheckBox;
                toggle.Checked += editor.UpdateFlagCheckBox;
                toggle.Unchecked += editor.UpdateFlagCheckBox;
                if (source == editor.A_FlagWrap)
                    wrap = toggle;
                if (source == editor.A_FlagUnwrap)
                    unwrap = toggle;
                group = new StackPanel { Margin = new Thickness(5, 2, 8, 5) };
                FlagPanel.Children.Add(group);
                group.Children.Add(toggle);
                fields.Add(field with { Control = toggle });
                continue;
            }

            if (group == null || key is "A_FlagMinimumLevel" or "A_FlagWeaponType")
            {
                group = new StackPanel { Margin = new Thickness(5, 2, 8, 5) };
                FlagPanel.Children.Add(group);
            }
            var row = new DockPanel { Margin = new Thickness(4, 2, 0, 2) };
            group.Children.Add(row);
            if (key == "LegacyMarketProfession")
                label = "Market profession";
            var caption = new Label { Content = label, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(caption, Dock.Left);
            row.Children.Add(caption);
            Control input;
            if (source is IntegerUpDown number)
            {
                input = new IntegerUpDown { Minimum = number.Minimum, Maximum = number.Maximum, Value = null };
            }
            else if (source is ComboBox choice)
            {
                var combo = new ComboBox();
                foreach (var option in choice.Items.OfType<ComboBoxItem>())
                    combo.Items.Add(option.Content.ToString());
                input = combo;
            }
            else
                continue;
            input.Name = key;
            input.Margin = new Thickness(6, 0, 0, 0);
            row.Children.Add(input);
            fields.Add(field with { Control = input });
        }

        if (wrap != null && unwrap != null)
        {
            wrap.Checked += (_, _) => { if (unwrap.IsChecked == true) unwrap.IsChecked = false; };
            unwrap.Checked += (_, _) => { if (wrap.IsChecked == true) wrap.IsChecked = false; };
        }
    }

    private void TemplateList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        selected = TemplateList.SelectedIndex > 0 ? editor.Templates[TemplateList.SelectedIndex - 1] : null;
        TemplateName.Text = selected?.Name ?? "";
        DeleteButton.IsEnabled = selected != null;
        foreach (var field in fields)
        {
            object? value = null;
            if (selected != null && selected.Values.TryGetValue(field.Control.Name, out int stored))
                value = field.Control is CheckBox or RadioButton ? (object)(stored != 0) : stored;
            field.Show(value);
        }
        npcRows.Clear();
        if (selected != null)
            foreach (var row in selected.NpcData)
                npcRows.Add(AppearanceFlagNPC.Parser.ParseFrom(Convert.FromBase64String(row)));
    }

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        var source = editor.TemplateSource();
        if (source == null)
            return;
        foreach (var field in fields)
        {
            var value = field.Read(source);
            if (value is false && AbsentFlags.SelectedIndex == 0)
                value = null;
            field.Show(value);
        }
        npcRows.Clear();
        if (editor.IsModern)
            foreach (var row in source.Flags.Npcsaledata)
                npcRows.Add(row.Clone());
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string name = TemplateName.Text.Trim();
        if (name.Length == 0 || editor.Templates.Any(t => t != selected && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "Enter a unique template name.", Title);
            TemplateName.Focus();
            return;
        }
        if (editor.IsModern && (!NpcTable.CommitEdit(DataGridEditingUnit.Cell, true) ||
            !NpcTable.CommitEdit(DataGridEditingUnit.Row, true)))
            return;

        var template = new FlagTemplate { Name = name };
        foreach (var field in fields)
        {
            var value = field.Value;
            if (value == null || field.Control is ComboBox && value is -1)
                continue;
            template.Values[field.Control.Name] = Convert.ToInt32(value);
        }
        if (template.Values.GetValueOrDefault("A_FlagNPC") == 1)
            template.NpcData = npcRows.Select(row => Convert.ToBase64String(row.ToByteArray())).ToList();
        if (selected == null)
            editor.Templates.Add(template);
        else
            editor.Templates[editor.Templates.IndexOf(selected)] = template;
        MainWindow.SaveEditorSettings();
        Close();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (selected == null || MessageBox.Show(this, $"Delete template “{selected.Name}”?", Title,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        editor.Templates.Remove(selected);
        MainWindow.SaveEditorSettings();
        Close();
    }
}
