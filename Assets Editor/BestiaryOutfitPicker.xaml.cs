using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Assets_Editor.StaticAssets;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public partial class BestiaryOutfitPicker : Window
{
    private readonly DatEditor editor;
    private readonly ObjectThumbnails thumbnails = new();
    private Dictionary<uint, FrameGroup> groups = [];
    internal bool IsItem => ItemMode.IsChecked == true;
    internal uint SelectedId => ((ShowList)Choices.SelectedItem).Id;

    internal BestiaryOutfitPicker(Window owner, DatEditor editor, Outfit outfit, bool itemsOnly = false, bool outfitsOnly = false)
    {
        Owner = owner;
        this.editor = editor;
        InitializeComponent();
        if (itemsOnly || outfitsOnly)
        {
            Title = itemsOnly ? "Choose item" : "Choose outfit";
            ItemMode.Visibility = Visibility.Collapsed;
        }
        ItemMode.IsChecked = outfit.HasItemId;
        Filter(outfit.HasItemId ? outfit.ItemId : outfit.LookType);
        Loaded += (_, _) => Refresh();
        Closed += (_, _) => thumbnails.Clear();
    }

    private void FilterChanged(object sender, RoutedEventArgs e) => Filter(null);

    private void Filter(uint? id)
    {
        thumbnails.Clear();
        var source = IsItem ? MainWindow.appearances.Object : MainWindow.appearances.Outfit;
        string search = Search.Text.Trim();
        var matches = source.Where(a => a.FrameGroup.Count > 0 && (a.Id.ToString().Contains(search) ||
            a.Name.Contains(search, System.StringComparison.OrdinalIgnoreCase))).OrderBy(a => a.Id).ToArray();
        groups = matches.ToDictionary(item => item.Id, item => item.FrameGroup[0]);
        var rows = matches.Select(item => new ShowList { Id = item.Id, Name = item.Name }).ToArray();
        Choices.ItemsSource = rows;
        Choices.SelectedItem = rows.FirstOrDefault(row => row.Id == id);
        if (Choices.SelectedItem != null)
            Choices.ScrollIntoView(Choices.SelectedItem);
        Refresh();
    }

    private void Refresh() => thumbnails.Refresh(Choices, row =>
        editor.LoadAppearanceThumbnail(thumbnails, row, groups[row.Id], IsItem ? 1 : 0));

    private void Scrolled(object sender, ScrollChangedEventArgs e) => Refresh();

    private void SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        Select.IsEnabled = Choices.SelectedItem != null;

    private void Confirm(object sender, RoutedEventArgs e)
    {
        if (Choices.SelectedItem != null)
            DialogResult = true;
    }

    private void DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Choices, e.OriginalSource as DependencyObject) is ListViewItem)
            Confirm(sender, e);
    }
}
