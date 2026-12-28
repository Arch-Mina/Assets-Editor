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
    private Paragraph? streaming;
    private Button? activity;
    private Paragraph? steps;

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
            Content = icon.HasValue ? new PackIcon { Kind = icon.Value } : new Emoji.Wpf.TextBlock
            {
                Text = title, TextTrimming = TextTrimming.CharacterEllipsis
            },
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
        if (ready) bridge.Send(new { command = "mcp_agents" });
    }

    private void BackClick(object sender, RoutedEventArgs e)
    {
        if (Preferences.Visibility == Visibility.Visible) Save();
        else current = null;
        ShowPage();
        SetStatus(Account(Service));
    }

    private void ShowPage()
    {
        Settings.Visibility = ChatPage.Visibility = Composer.Visibility = Visibility.Visible;
        QuotaNotice.Visibility = Visibility.Collapsed;
        CopilotToken.Clear();
        foreach (var row in apiRows.Values) row.Key.Clear();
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
            Transcript.Children.Add(new Emoji.Wpf.TextBlock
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
                SelectProvider(chat.Provider);
                ShowPage();
                Input.Focus();
            });
            open.Height = 50;
            open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var caption = new StackPanel();
            caption.Children.Add(new Emoji.Wpf.TextBlock { Text = chat.Title, TextTrimming = TextTrimming.CharacterEllipsis });
            caption.Children.Add(new Emoji.Wpf.TextBlock { Text = $"{chat.Messages.LastOrDefault()?.Time:g}  ·  {providers.FirstOrDefault(item => (string)item.Tag == chat.Provider)?.Content}", FontSize = 11, Opacity = .75 });
            open.Content = caption;
            row.Children.Add(open);
            Transcript.Children.Add(row);
        }
    }

    private Emoji.Wpf.RichTextBox Selectable(string text) => new()
    {
        IsReadOnly = true, IsUndoEnabled = false, Text = text,
        Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(1, 2, 1, 2),
        Style = (Style)FindResource("EditorTextInput"), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    // Build plain runs only. A model response must never load XAML, images or external links.
    private string SelectedTranscript()
    {
        var selection = Scroll.Selection;
        var start = selection.Start;
        var result = new System.Text.StringBuilder();
        for (var point = start; point != null && point.CompareTo(selection.End) < 0;
             point = point.GetNextContextPosition(LogicalDirection.Forward))
        {
            if (point.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.ElementStart ||
                point.GetAdjacentElement(LogicalDirection.Forward) is not Emoji.Wpf.EmojiInline emoji) continue;
            result.Append(new TextRange(start, point).Text);
            result.Append(emoji.Text);
            start = emoji.ElementEnd;
        }
        if (start.CompareTo(selection.End) < 0) result.Append(new TextRange(start, selection.End).Text);
        return result.ToString();
    }

    private static void AddColoredText(Paragraph paragraph, string text)
    {
        var run = new Run(text);
        paragraph.Inlines.Add(run);
        if (text.Any(c => c >= 0x2000)) Emoji.Wpf.FlowDocumentExtensions.SubstituteGlyphs(run);
    }

    private static void FormatMessage(Section body, string text)
    {
        if (!text.Contains('`') && !text.Contains("**") && !text.StartsWith('#') && !text.Contains("\n#"))
        {
            var plain = new Paragraph { Margin = new Thickness(0) };
            AddColoredText(plain, text);
            body.Blocks.Add(plain);
            return;
        }
        var mono = new FontFamily("Consolas");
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
                paragraph.SetResourceReference(TextElement.BackgroundProperty, "MaterialDesignTextFieldBoxBackground");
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
                {
                    var snippet = new Run(match.Value[1..^1]) { FontFamily = mono };
                    snippet.SetResourceReference(TextElement.BackgroundProperty, "MaterialDesignTextFieldBoxBackground");
                    paragraph.Inlines.Add(snippet);
                }
                else paragraph.Inlines.Add(new Bold(new Run(match.Value[2..^2])));
                start = match.Index + match.Length;
            }
            if (start < content.Length) paragraph.Inlines.Add(new Run(content[start..]));
        }
        foreach (var run in body.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines)
            .SelectMany(i => i is Span span ? span.Inlines.AsEnumerable() : new[] { i }).OfType<Run>().ToArray())
            if (run.Text.Any(c => c >= 0x2000)) Emoji.Wpf.FlowDocumentExtensions.SubstituteGlyphs(run);
    }

    private void AddMessage(Message message)
    {
        bool user = message.Author.StartsWith("You", StringComparison.Ordinal);
        var body = new Section
        {
            Margin = user ? new Thickness(30, 4, 0, 4) : new Thickness(0, 3, 10, 3),
            Padding = new Thickness(10, 4, 8, 7)
        };
        if (user) body.SetResourceReference(TextElement.BackgroundProperty, "EditorAccentTint");

        var header = new Paragraph { Margin = new Thickness(0) };
        header.Inlines.Add(new Bold(new Run(message.Author)));
        header.Inlines.Add(new Run($"   {message.Time:t}  {message.Info}   ") { FontSize = 11 });
        header.Inlines.Add(new InlineUIContainer(ActionButton("Copy message", () => Copy(message.Text), PackIconKind.ContentCopy)));
        body.Blocks.Add(header);
        if (reply == message)
        {
            streaming = new Paragraph { Margin = new Thickness(0) };
            body.Blocks.Add(streaming);
        }
        else if (message.Text.Length > 0) FormatMessage(body, message.Text);
        foreach (var file in message.Files)
            body.Blocks.Add(new Paragraph(new InlineUIContainer(ActionButton(file.Name, () => Preview(file)))));
        Scroll.Document.Blocks.Add(body);
        if (message.Steps.Count == 0 && request != message) return;

        var details = new Paragraph() { FontSize = 12, Margin = new Thickness(12, 0, 0, 6) };
        AddColoredText(details, string.Join(Environment.NewLine, message.Steps));
        var toggle = new Paragraph { Margin = new Thickness(0) };
        var button = ActionButton(ActivityLabel(message), () =>
        {
            if (details.Parent != null) Scroll.Document.Blocks.Remove(details);
            else Scroll.Document.Blocks.InsertAfter(toggle, details);
        });
        toggle.Inlines.Add(new InlineUIContainer(button));
        toggle.Inlines.Add(new InlineUIContainer(ActionButton("Copy steps", () => Copy(string.Join(Environment.NewLine, message.Steps)), PackIconKind.ContentCopy)));
        Scroll.Document.Blocks.Add(toggle);
        if (request == message)
        {
            activity = button;
            steps = details;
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
        AddColoredText(steps, (request.Steps.Count == 1 ? "" : "\n") + text);
        activity.Content = ActivityLabel(request);
        SetStatus(text);
    }

    private void AppendReply(string text, bool complete)
    {
        bool follow = Scroll.ExtentHeight - Scroll.ViewportHeight - Scroll.VerticalOffset < 36;
        if (reply == null)
        {
            reply = new Message { Author = Provider.SelectedItem is ComboBoxItem item ? (string)item.Content : Service };
            current.Messages.Add(reply);
            AddMessage(reply);
        }
        if (complete)
        {
            if (text.Length != 0) reply.Text = text;
            if (streaming.Parent is Section section)
            {
                section.Blocks.Remove(streaming);
                FormatMessage(section, reply.Text);
            }
            streaming = null;
            reply = null;
        }
        else
        {
            reply.Text += text;
            AddColoredText(streaming, text);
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
            row.Children.Add(new Emoji.Wpf.TextBlock
            {
                Text = item.Text.Length != 0 ? item.Text.ReplaceLineEndings(" ") : item.Files.FirstOrDefault()?.Name,
                ToolTip = item.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            QueuePanel.Children.Add(row);
        }
    }
}
