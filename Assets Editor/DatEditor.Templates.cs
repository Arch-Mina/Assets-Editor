using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public sealed class FlagTemplate
{
    public string Name { get; set; } = "";
    public Dictionary<string, int> Values { get; set; } = [];
    public List<string> NpcData { get; set; } = [];
}

public partial class DatEditor
{
    private TemplatesWindow? templatesWindow;
    internal event EventHandler? TemplateSourceChanged;

    internal List<FlagTemplate> Templates => IsModern
        ? MainWindow.SettingsList.AssetTemplates : MainWindow.SettingsList.LegacyTemplates;

    internal IEnumerable<FlagField> TemplateFields()
    {
        batchFields ??= CreateBatchFields();
        foreach (var field in batchFields)
        {
            if (field.Control is TextBox)
                continue;
            // Legacy versions expose different subsets of the DAT flags.
            if (IsLegacy && IsHiddenFlag(field.Control))
                continue;
            yield return field;
        }
    }

    private bool IsHiddenFlag(FrameworkElement control)
    {
        for (var element = control; element != null && element != PropertiesTab; element = element.Parent as FrameworkElement)
            if (element.Visibility == Visibility.Collapsed)
                return true;
        return false;
    }

    private void RestoreTemplatesWindow(object? sender, EventArgs e)
    {
        ContentRendered -= RestoreTemplatesWindow;
        if (templatesWindow == null)
            ShowTemplatesWindow();
    }

    private void TemplatesMenu_Click(object sender, RoutedEventArgs e)
    {
        if (templatesWindow != null)
        {
            templatesWindow.Close();
            return;
        }
        ShowTemplatesWindow();
    }

    private void ShowTemplatesWindow()
    {
        TemplatesMenu.IsChecked = true;
        templatesWindow = new TemplatesWindow(this) { Owner = this };
        templatesWindow.Closed += (_, _) =>
        {
            templatesWindow = null;
            TemplatesMenu.IsChecked = false;
        };
        templatesWindow.Show();
    }

    internal Appearance? TemplateSource()
    {
        if (loadedAppearance == null)
            return null;
        var source = CurrentObjectAppearance.Clone();
        source.Flags ??= new();
        if (hasPropertyChanges)
        {
            foreach (var field in TemplateFields())
            {
                var value = field.Value;
                if (value == null || (field.Control is ComboBox && value is -1))
                    continue;
                if (batchBaseline != null && Equals(value, batchBaseline[batchFields!.IndexOf(field)]))
                    continue;
                if (!Equals(value, field.Read(source)))
                    field.Write(source, value);
            }
            if (IsModern && A_FlagNPC.IsChecked == true && (batchBaseline == null || !NpcDataList.SequenceEqual(batchNpcBaseline)))
            {
                source.Flags.Npcsaledata.Clear();
                source.Flags.Npcsaledata.Add(NpcDataList.Select(row => row.Clone()));
            }
        }
        return source;
    }

    internal void NextTemplateObject()
    {
        if (hasPropertyChanges)
        {
            StatusBar.ShowMessage("Save the current changes before moving to the next object.");
            return;
        }
        int next = ObjListView.SelectedItems.Cast<ShowList>().Select(item => ObjListView.Items.IndexOf(item))
            .DefaultIfEmpty(-1).Max() + 1;
        if (next >= ObjListView.Items.Count)
        {
            StatusBar.ShowMessage("No next object.");
            return;
        }
        ObjListView.SelectRange(next, 1);
        ObjListView.ScrollIntoView(ObjListView.Items[next]);
    }

    internal void ApplyTemplate(FlagTemplate template, bool advance)
    {
        if (!isObjectLoaded || ObjListView.SelectedItems.Count == 0)
        {
            StatusBar.ShowMessage("Select an object first.");
            return;
        }
        if (hasPropertyChanges)
        {
            StatusBar.ShowMessage("Save the current changes before applying a template.");
            return;
        }

        var changes = new List<(FlagField Field, object Value)>();
        foreach (var field in TemplateFields())
        {
            if (!template.Values.TryGetValue(field.Control.Name, out int value))
                continue;
            if (field.Control is CheckBox)
                changes.Add((field, value != 0));
            else
                changes.Add((field, value));
        }
        List<AppearanceFlagNPC>? npcData = null;
        if (IsModern && template.Values.GetValueOrDefault("A_FlagNPC") == 1 && template.NpcData.Count > 0)
        {
            npcData = template.NpcData.Select(row => AppearanceFlagNPC.Parser.ParseFrom(Convert.FromBase64String(row))).ToList();
        }
        var ids = ApplyFlagChanges($"apply template {template.Name}", changes, npcData);
        StatusBar.ShowMessage($"Applied {template.Name} to {ids.Count} object(s).");
        if (advance)
            NextTemplateObject();
    }
}
