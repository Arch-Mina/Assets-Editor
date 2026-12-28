using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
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
            Content = icon.HasValue ? new PackIcon { Kind = icon.Value } : new ChatLabel
            {
                Caption = title, TextTrimming = TextTrimming.CharacterEllipsis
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
        Heading.Caption = "Preferences";
        if (ready) bridge.Send(new { command = "mcp_agents" });
    }

    private void BackClick(object sender, RoutedEventArgs e)
    {
        if (Preferences.Visibility == Visibility.Visible) Save();
        else
        {
            current?.Release();
            current = null;
        }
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
        Heading.Caption = current?.Title ?? "Conversations";
        Transcript.Children.Clear();
        Scroll.Document.Blocks.Clear();
        Scroll.Visibility = current == null ? Visibility.Collapsed : Visibility.Visible;
        ConversationList.Visibility = current == null ? Visibility.Visible : Visibility.Collapsed;
        ShowQueue();
        if (current != null)
        {
            firstMessage = current.Index.Count;
            LoadPreviousMessages();
            // The transcript was collapsed while the conversation list was visible.
            var opened = current;
            Dispatcher.InvokeAsync(() =>
            {
                if (current != opened || !Scroll.IsVisible) return;
                Scroll.UpdateLayout();
                Scroll.ScrollToEnd();
            }, DispatcherPriority.Loaded);
            return;
        }
        ConversationList.ScrollToTop();
        if (history.Conversations.Count == 0)
            Transcript.Children.Add(new ChatLabel
            {
                Caption = "Send a message to start a conversation.\nManage accounts in Preferences.",
                Opacity = .7, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 40, 0, 0)
            });
        foreach (var chat in history.Conversations.OrderByDescending(c => c.Index.LastOrDefault()?.Time))
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var remove = ActionButton("Delete conversation", () =>
            {
                if (MessageBox.Show(Window.GetWindow(this), "Delete this conversation and its local attachments?",
                    "Asset Chat", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                history.Conversations.Remove(chat);
                if (Save())
                {
                    foreach (var file in chat.Index.SelectMany(m => m.Files).Concat(chat.Queue.SelectMany(m => m.Files)))
                        RemoveFile(file);
                    try { history.RemoveMessages(chat); }
                    catch (Exception) { SetStatus("Could not remove local chat messages."); }
                }
                else history.Conversations.Add(chat);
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
            caption.Children.Add(new ChatLabel { Caption = chat.Title, TextTrimming = TextTrimming.CharacterEllipsis });
            caption.Children.Add(new ChatLabel { Caption = $"{chat.Index.LastOrDefault()?.Time:g}  ·  {providers.FirstOrDefault(item => (string)item.Tag == chat.Provider)?.Content}", FontSize = 11, Opacity = .75 });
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
        SubstituteEmoji(run);
    }

    private static void SubstituteEmoji(Run run)
    {
        // Skip ordinary punctuation such as the ellipsis in tool progress messages.
        if (run.Text.Any(c => char.IsHighSurrogate(c) || c == '\uFE0F' ||
            c is >= '\u2300' and <= '\u23FF' or >= '\u25AA' and <= '\u27BF' or >= '\u2B00' and <= '\u2BFF'))
            Emoji.Wpf.FlowDocumentExtensions.SubstituteGlyphs(run);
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
            SubstituteEmoji(run);
    }

    private int firstMessage;

    private void LoadPreviousMessages()
    {
        int start = Math.Max(0, firstMessage - 20);
        Message[] page;
        try { page = current.ReadRange(history, start, firstMessage - start); }
        catch (Exception) { SetStatus("Could not read chat messages."); return; }
        var anchor = Scroll.Document.Blocks.FirstBlock;
        foreach (var message in page) AddMessage(message, anchor);
        firstMessage = start;
    }

    private void TranscriptScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (current == null || firstMessage == 0 || e.VerticalChange >= 0 || e.VerticalOffset > 24) return;
        var anchor = Scroll.Document.Blocks.FirstBlock?.ContentStart;
        if (anchor == null) return;
        double top = anchor.GetCharacterRect(LogicalDirection.Forward).Top;
        LoadPreviousMessages();
        Scroll.UpdateLayout();
        var offset = anchor.GetCharacterRect(LogicalDirection.Forward).Top - top;
        if (double.IsFinite(offset)) Scroll.ScrollToVerticalOffset(Scroll.VerticalOffset + offset);
    }

    private void AddMessage(Message message, Block? before = null)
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
        if (before == null) Scroll.Document.Blocks.Add(body);
        else Scroll.Document.Blocks.InsertBefore(before, body);
        if (message.Steps.Count == 0 && request != message) return;

        Paragraph? details = null;
        var toggle = new Paragraph { Margin = new Thickness(0) };
        var button = ActionButton(ActivityLabel(message), () =>
        {
            if (details != null)
            {
                Scroll.Document.Blocks.Remove(details);
                details = null;
            }
            else
            {
                details = new Paragraph { FontSize = 12, Margin = new Thickness(12, 0, 0, 6) };
                AddColoredText(details, string.Join(Environment.NewLine, message.Steps));
                Scroll.Document.Blocks.InsertAfter(toggle, details);
            }
            if (request == message) steps = details;
        });
        toggle.Inlines.Add(new InlineUIContainer(button));
        toggle.Inlines.Add(new InlineUIContainer(ActionButton("Copy steps", () => Copy(string.Join(Environment.NewLine, message.Steps)), PackIconKind.ContentCopy)));
        if (before == null) Scroll.Document.Blocks.Add(toggle);
        else Scroll.Document.Blocks.InsertBefore(before, toggle);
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
        current.Changed(request);
        if (steps != null) AddColoredText(steps, (request.Steps.Count == 1 ? "" : "\n") + text);
        activity.Content = ActivityLabel(request);
        SetStatus(text);
    }

    private void AppendReply(string text, bool complete)
    {
        bool follow = Scroll.ExtentHeight - Scroll.ViewportHeight - Scroll.VerticalOffset < 36;
        if (reply == null)
        {
            reply = new Message { Author = Provider.SelectedItem is ComboBoxItem item ? (string)item.Content : Service };
            current.Add(reply);
            AddMessage(reply);
        }
        current.Changed(reply);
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
            row.Children.Add(new ChatLabel
            {
                Caption = item.Text.Length != 0 ? item.Text.ReplaceLineEndings(" ") : item.Files.FirstOrDefault()?.Name,
                ToolTip = item.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            QueuePanel.Children.Add(row);
        }
    }
}
