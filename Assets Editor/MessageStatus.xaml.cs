using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Assets_Editor;

public partial class MessageStatus : UserControl
{
    private sealed class Entry(string text)
    {
        public string Text { get; } = text;
        public int Count { get; set; }
    }

    private readonly LinkedList<Entry> history = [];
    private readonly Dictionary<string, LinkedListNode<Entry>> entries = [];

    public MessageStatus() => InitializeComponent();

    public void ShowMessage(string text)
    {
        Message.Text = text;
        if (entries.TryGetValue(text, out var node))
            history.Remove(node);
        else
            entries.Add(text, node = new LinkedListNode<Entry>(new Entry(text)));
        node.Value.Count++;
        history.AddFirst(node);
    }

    private string FormatHistory() => string.Join(Environment.NewLine,
        history.Select(entry => $"×{entry.Count}  {entry.Text}"));

    private void History_Click(object sender, RoutedEventArgs e)
    {
        var list = new ListBox
        {
            ItemsSource = history.ToArray(),
            ItemTemplate = (DataTemplate)Resources["MessageEntry"],
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(8)
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var copy = new Button
        {
            Content = "Copy all",
            IsEnabled = history.Count > 0,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var feedback = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        copy.Click += (_, _) => ClipboardManager.CopyText(FormatHistory(), "Message history", message => feedback.Text = message);
        var footer = new DockPanel { Margin = new Thickness(12, 0, 12, 12) };
        DockPanel.SetDock(copy, Dock.Right);
        footer.Children.Add(copy);
        footer.Children.Add(feedback);
        var content = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        content.Children.Add(footer);
        content.Children.Add(list);
        new Window
        {
            Owner = Window.GetWindow(this),
            Title = "Message history",
            Style = (Style)FindResource("MaterialDesignWindow"),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Width = 480,
            Height = 380,
            Content = content
        }.ShowDialog();
    }
}
