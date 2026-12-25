using System.Windows;
using System.Windows.Controls;

namespace Assets_Editor;

public partial class TemplatesWindow : Window
{
    private readonly DatEditor editor;
    private TemplateEditor? templateEditor;

    public TemplatesWindow(DatEditor editor)
    {
        InitializeComponent();
        this.editor = editor;
        RefreshTemplates();
    }

    private void RefreshTemplates()
    {
        TemplateButtons.Children.Clear();
        EmptyMessage.Visibility = editor.Templates.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var template in editor.Templates)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = template.Name, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
                ToolTip = template.Name,
                Height = 60,
                Margin = new Thickness(3),
                Padding = new Thickness(5)
            };
            button.Click += (_, _) => editor.ApplyTemplate(template, AutoAdvance.IsChecked == true);
            TemplateButtons.Children.Add(button);
        }
    }

    private void Next_Click(object sender, RoutedEventArgs e) => editor.NextTemplateObject();

    private void EditTemplates_Click(object sender, RoutedEventArgs e)
    {
        if (templateEditor != null)
        {
            if (templateEditor.WindowState == WindowState.Minimized)
                templateEditor.WindowState = WindowState.Normal;
            templateEditor.Activate();
            return;
        }

        templateEditor = new TemplateEditor(editor) { Owner = this };
        templateEditor.Closed += (_, _) =>
        {
            templateEditor = null;
            RefreshTemplates();
        };
        templateEditor.Show();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
