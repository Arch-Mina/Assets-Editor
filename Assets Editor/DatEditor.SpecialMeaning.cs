using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Google.Protobuf.Reflection;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public partial class DatEditor
{
    private void SpecialMeaning_Click(object sender, RoutedEventArgs e)
    {
        if (!IsModern)
            return;

        var before = MainWindow.appearances.SpecialMeaningAppearanceIds?.Clone();
        var dialog = new SpecialMeaningDialog(this, before);
        if (dialog.ShowDialog() != true || Equals(before, dialog.Result))
            return;

        var after = dialog.Result;
        int previous = projectRevision;
        int next = ++nextRevision;
        void Restore(SpecialMeaningAppearanceIds? value, int revision)
        {
            MainWindow.appearances.SpecialMeaningAppearanceIds = value?.Clone();
            projectRevision = revision;
        }

        Restore(after, next);
        history.Add("edit special meaning appearances", () => Restore(before, previous), () => Restore(after, next));
    }
}

internal sealed class SpecialMeaningDialog : Window
{
    private sealed record Item(uint Id, string Name, FrameGroup Group)
    {
        public string Label => $"{Id}  {Name}";
    }

    private readonly Dictionary<FieldDescriptor, TextBox> inputs = new();
    private readonly ObjectThumbnails previews = new();
    private readonly Dictionary<uint, Item> items;
    private readonly SpecialMeaningAppearanceIds? original;
    internal SpecialMeaningAppearanceIds? Result { get; private set; }

    internal SpecialMeaningDialog(DatEditor editor, SpecialMeaningAppearanceIds? original)
    {
        this.original = original;
        Owner = editor;
        Title = "Special Meaning Appearances";
        Style = (Style)editor.FindResource("MaterialDesignWindow");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Width = 660;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        Closed += (_, _) => previews.Clear();

        items = MainWindow.appearances.Object.Where(item => item.FrameGroup.Count > 0)
            .OrderBy(item => item.Id).ToDictionary(item => item.Id, item => new Item(item.Id, item.Name, item.FrameGroup[0]));
        var options = items.Values.ToArray();
        var panel = new StackPanel { Margin = new Thickness(16) };
        Content = panel;
        foreach (var field in SpecialMeaningAppearanceIds.Descriptor.Fields.InFieldNumberOrder())
            panel.Children.Add(CreateRow(editor, field, options));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var save = new Button { Content = "Save", IsDefault = true, Margin = new Thickness(0, 10, 8, 0) };
        save.Click += (_, _) => Save();
        buttons.Children.Add(save);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 10, 0, 0) });
        panel.Children.Add(buttons);
    }

    private DockPanel CreateRow(DatEditor editor, FieldDescriptor field, Item[] options)
    {
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        string label = field.Name[..^3].Replace('_', ' ');
        row.Children.Add(new TextBlock
        {
            Text = char.ToUpperInvariant(label[0]) + label[1..], Width = 178, VerticalAlignment = VerticalAlignment.Center
        });
        var id = new TextBox { Width = 88, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        inputs.Add(field, id);
        row.Children.Add(id);
        var image = new Image { Width = 36, Height = 36, Margin = new Thickness(0, 0, 8, 0) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        row.Children.Add(image);
        var choice = new ComboBox
        {
            ItemsSource = options, DisplayMemberPath = nameof(Item.Label), MaxDropDownHeight = 340,
            VerticalAlignment = VerticalAlignment.Center, IsTextSearchEnabled = true
        };
        VirtualizingPanel.SetIsVirtualizing(choice, true);
        ScrollViewer.SetCanContentScroll(choice, true);
        choice.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        row.Children.Add(choice);

        var preview = new ShowList();
        image.SetBinding(Image.SourceProperty, nameof(ShowList.Image));
        image.DataContext = preview;
        id.TextChanged += (_, _) =>
        {
            previews.Remove(preview);
            var item = uint.TryParse(id.Text, out uint value) ? items.GetValueOrDefault(value) : null;
            choice.SelectedItem = item;
            if (item != null)
                editor.LoadAppearanceThumbnail(previews, preview, item.Group, 1);
        };
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedItem is Item item && id.Text != item.Id.ToString())
                id.Text = item.Id.ToString();
        };
        if (original != null && field.Accessor.HasValue(original))
            id.Text = field.Accessor.GetValue(original).ToString();
        return row;
    }

    private void Save()
    {
        var updated = original?.Clone() ?? new SpecialMeaningAppearanceIds();
        foreach (var (field, input) in inputs)
        {
            string text = input.Text.Trim();
            if (text.Length == 0)
            {
                field.Accessor.Clear(updated);
                continue;
            }
            if (!uint.TryParse(text, out uint id) || !items.ContainsKey(id) &&
                !(field.Accessor.HasValue(updated) && (uint)field.Accessor.GetValue(updated) == id))
            {
                MessageBox.Show(this, "Enter an existing item ID or clear the field.", Title);
                input.Focus();
                return;
            }
            field.Accessor.SetValue(updated, id);
        }
        Result = updated.CalculateSize() == 0 ? null : updated;
        DialogResult = true;
    }
}
