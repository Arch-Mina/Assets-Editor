using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;
using static Assets_Editor.ChatHistory;

namespace Assets_Editor;

public partial class AssetChat
{
    private Run? streaming;
    private Button? activity;
    private Run? steps;

    private void Copy(string text)
    {
        try { Clipboard.SetText(text); }
        catch (Exception) { SetStatus("Clipboard unavailable."); }
    }

    private Button ActionButton(string title, Action run, PackIconKind? icon = null)
    {
        var button = new Button
        {
            ToolTip = title,
            Content = icon.HasValue ? new PackIcon { Kind = icon.Value } : title,
            Style = (Style)FindResource(icon.HasValue ? "ChatIcon" : "ChatAction")
        };
        button.Click += (_, _) => run();
        return button;
    }

    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        Settings.Visibility = ChatPage.Visibility = Composer.Visibility = Visibility.Collapsed;
        Preferences.Visibility = Back.Visibility = Visibility.Visible;
        Heading.Text = "Preferences";
    }

    private void BackClick(object sender, RoutedEventArgs e)
    {
        if (Preferences.Visibility == Visibility.Visible) Save();
        else current = null;
        ShowPage();
        SetStatus(Account(Service).Text);
    }

    private void ShowPage()
    {
        Settings.Visibility = ChatPage.Visibility = Composer.Visibility = Visibility.Visible;
        Preferences.Visibility = Visibility.Collapsed;
        Back.Visibility = current == null ? Visibility.Collapsed : Visibility.Visible;
        Heading.Text = current?.Title ?? "Conversations";
        Transcript.Children.Clear();
        Scroll.Document.Blocks.Clear();
        Scroll.Visibility = current == null ? Visibility.Collapsed : Visibility.Visible;
        ConversationList.Visibility = current == null ? Visibility.Visible : Visibility.Collapsed;
        ShowQueue();
        if (current != null)
        {
            foreach (var m in current.Messages) AddMessage(m);
            Scroll.ScrollToEnd();
            return;
        }
        ConversationList.ScrollToTop();
        if (history.Conversations.Count == 0)
            Transcript.Children.Add(new TextBlock
            {
                Text = "Send a message to start a conversation.\nManage accounts in Preferences.",
                Opacity = .7, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 40, 0, 0)
            });
        foreach (var chat in history.Conversations.OrderByDescending(c => c.Messages.LastOrDefault()?.Time))
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var remove = ActionButton("Delete conversation", () =>
            {
                if (MessageBox.Show(Window.GetWindow(this), "Delete this conversation and its local attachments?",
                    "Asset Chat", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                history.Conversations.Remove(chat);
                Save();
                foreach (var file in chat.Messages.Concat(chat.Queue).SelectMany(m => m.Files)) RemoveFile(file);
                ShowPage();
            }, PackIconKind.DeleteOutline);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var open = ActionButton(chat.Title, () =>
            {
                current = chat;
                Provider.SelectedIndex = chat.Provider == "copilot" ? 1 : 0;
                ShowPage();
                Input.Focus();
            });
            open.Height = 50;
            open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var caption = new StackPanel();
            caption.Children.Add(new TextBlock { Text = chat.Title, TextTrimming = TextTrimming.CharacterEllipsis });
            caption.Children.Add(new TextBlock { Text = $"{chat.Messages.LastOrDefault()?.Time:g}  ·  {chat.Provider}", FontSize = 11, Opacity = .75 });
            open.Content = caption;
            row.Children.Add(open);
            Transcript.Children.Add(row);
        }
    }

    private static TextBox Selectable(string text) => new()
    {
        IsReadOnly = true, IsUndoEnabled = false, TextWrapping = TextWrapping.Wrap, Text = text,
        Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(1, 2, 1, 2),
        Style = null, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    // Build plain runs only. A model response must never load XAML, images or external links.
    private static void FormatMessage(Section body, string text)
    {
        var mono = new FontFamily("Consolas");
        var shade = new SolidColorBrush(Color.FromArgb(32, 128, 128, 128));
        bool code = false;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                code = !code;
                continue;
            }
            var paragraph = new Paragraph { Margin = new Thickness(0) };
            body.Blocks.Add(paragraph);
            if (code)
            {
                paragraph.FontFamily = mono;
                paragraph.Background = shade;
                paragraph.Inlines.Add(new Run(line));
                continue;
            }
            int heading = line.TakeWhile(c => c == '#').Count();
            if (heading is > 0 and <= 6 && line.ElementAtOrDefault(heading) == ' ')
            {
                paragraph.FontSize = heading == 1 ? 17 : 15;
                paragraph.FontWeight = FontWeights.SemiBold;
                paragraph.Margin = new Thickness(0, 4, 0, 3);
            }
            else heading = 0;
            string content = heading > 0 ? line[(heading + 1)..] : line;
            int start = 0;
            foreach (Match match in Regex.Matches(content, @"`[^`]+`|\*\*[^*]+\*\*"))
            {
                paragraph.Inlines.Add(new Run(content[start..match.Index]));
                if (match.Value[0] == '`')
                    paragraph.Inlines.Add(new Run(match.Value[1..^1]) { FontFamily = mono, Background = shade });
                else paragraph.Inlines.Add(new Bold(new Run(match.Value[2..^2])));
                start = match.Index + match.Length;
            }
            paragraph.Inlines.Add(new Run(content[start..]));
        }
    }

    private void AddMessage(Message message)
    {
        bool user = message.Author.StartsWith("You", StringComparison.Ordinal);
        var body = new Section
        {
            Margin = user ? new Thickness(30, 4, 0, 4) : new Thickness(0, 3, 10, 3),
            Padding = new Thickness(10, 4, 8, 7),
            Background = user ? new SolidColorBrush(Color.FromArgb(32, 90, 150, 195)) : Brushes.Transparent
        };
        Scroll.Document.Blocks.Add(body);
        var header = new Paragraph { Margin = new Thickness(0) };
        header.Inlines.Add(new Bold(new Run(message.Author)));
        header.Inlines.Add(new Run($"   {message.Time:t}  {message.Info}   ") { FontSize = 11 });
        header.Inlines.Add(new InlineUIContainer(ActionButton("Copy message", () => Copy(message.Text), PackIconKind.ContentCopy)));
        body.Blocks.Add(header);
        if (reply == message)
        {
            streaming = new Run(message.Text);
            body.Blocks.Add(new Paragraph(streaming) { Margin = new Thickness(0) });
        }
        else if (message.Text.Length > 0) FormatMessage(body, message.Text);
        foreach (var file in message.Files)
            body.Blocks.Add(new Paragraph(new InlineUIContainer(ActionButton(file.Name, () => Preview(file)))));
        if (message.Steps.Count == 0 && request != message) return;

        var list = new Run(string.Join(Environment.NewLine, message.Steps));
        var details = new Paragraph(list) { FontSize = 12, Margin = new Thickness(12, 0, 0, 6) };
        var toggle = new Paragraph { Margin = new Thickness(0) };
        var button = ActionButton(ActivityLabel(message), () =>
        {
            if (details.Parent != null) Scroll.Document.Blocks.Remove(details);
            else Scroll.Document.Blocks.InsertAfter(toggle, details);
        });
        toggle.Inlines.Add(new InlineUIContainer(button));
        toggle.Inlines.Add(new InlineUIContainer(ActionButton("Copy steps", () => Copy(list.Text), PackIconKind.ContentCopy)));
        Scroll.Document.Blocks.Add(toggle);
        if (request == message)
        {
            activity = button;
            steps = list;
        }
    }

    private static string ActivityLabel(Message message)
    {
        string label = message.Steps.LastOrDefault() ?? "Working…";
        int args = label.IndexOf("  {", StringComparison.Ordinal);
        if (args > 0) label = label[..args];
        return $"{label}  ·  {message.Duration / 60}:{message.Duration % 60:00}  ·  {message.Steps.Count} steps";
    }

    private void Step(string text)
    {
        if (request == null || request.Steps.LastOrDefault() == text) return;
        request.Steps.Add(text);
        steps.Text = string.Join(Environment.NewLine, request.Steps);
        activity.Content = ActivityLabel(request);
        SetStatus(text);
    }

    private void AppendReply(string text, bool complete)
    {
        bool follow = Scroll.ExtentHeight - Scroll.ViewportHeight - Scroll.VerticalOffset < 36;
        if (reply == null)
        {
            reply = new Message { Author = Service == "copilot" ? "Copilot" : "Codex" };
            current.Messages.Add(reply);
            AddMessage(reply);
        }
        if (complete)
        {
            if (text.Length != 0) streaming.Text = text;
            reply.Text = streaming.Text;
            if (streaming.Parent is Paragraph paragraph && paragraph.Parent is Section section)
            {
                section.Blocks.Remove(paragraph);
                FormatMessage(section, reply.Text);
            }
            streaming = null;
            reply = null;
        }
        else
        {
            streaming.Text += text;
            reply.Text = streaming.Text;
        }
        if (follow) Scroll.ScrollToEnd();
    }

    private void ShowQueue()
    {
        QueuePanel.Children.Clear();
        if (current == null) return;
        foreach (var item in current.Queue)
        {
            var row = new DockPanel();
            var send = ActionButton("Send now", () => Submit(item));
            send.IsEnabled = steering == null && (busy ? steerReady && !stopping : CanSend);
            var remove = ActionButton("Remove", () =>
            {
                current.Queue.Remove(item);
                foreach (var file in item.Files) RemoveFile(file);
                ShowQueue();
                Save();
            }, PackIconKind.Close);
            remove.IsEnabled = item != steering;
            foreach (var button in new[] { remove, send })
            {
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
            }
            row.Children.Add(new TextBlock
            {
                Text = item.Text.Length != 0 ? item.Text.ReplaceLineEndings(" ") : item.Files.FirstOrDefault()?.Name,
                ToolTip = item.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            QueuePanel.Children.Add(row);
        }
    }
}
