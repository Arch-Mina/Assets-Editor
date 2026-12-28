using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Assets_Editor;

public partial class McpAccessWindow : Window
{
    private static McpAccessWindow? active;
    private static readonly Mutex DialogSlot = new(false, @"Local\AssetsEditor.McpAccess");
    private static readonly EventWaitHandle Replace = new(false, EventResetMode.AutoReset, @"Local\AssetsEditor.McpReplace");
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly Action<bool, bool, bool> respond;
    private bool ownsSlot;
    private bool allowed;

    internal McpAccessWindow(Window owner, string agent, string project, Action<bool, bool, bool> respond)
    {
        InitializeComponent();
        Owner = owner;
        AgentName.Text = agent;
        ProjectName.Text = project;
        this.respond = respond;
        timer.Tick += (_, _) => CheckSlot();
    }

    internal void ConfigureHistory(IEnumerable<ChatHistory.Conversation> chats, string quote, string query)
    {
        Title = "MCP chat history request";
        ConnectionOptions.Visibility = Visibility.Collapsed;
        HistoryOptions.Visibility = Visibility.Visible;
        UserRequest.Text = quote;
        SearchPhrase.Text = query;
        foreach (var chat in chats.OrderByDescending(c => c.Index.LastOrDefault()?.Time))
            Conversations.Items.Add(new ComboBoxItem
            {
                Content = $"{chat.Index.LastOrDefault()?.Time:g} · {chat.Title}", Tag = chat
            });
        AllowButton.Content = "Allow once";
        AllowButton.IsEnabled = false;
        Conversations.SelectionChanged += (_, _) => AllowButton.IsEnabled = Conversations.SelectedItem != null;
    }

    internal ChatHistory.Conversation? SelectedConversation =>
        (Conversations.SelectedItem as ComboBoxItem)?.Tag as ChatHistory.Conversation;

    internal void RequestAccess()
    {
        active?.Close();
        active = this;
        CheckSlot();
        timer.Start();
    }

    private void CheckSlot()
    {
        if (ownsSlot)
        {
            if (Replace.WaitOne(0)) Close();
            return;
        }

        try { ownsSlot = DialogSlot.WaitOne(0); }
        catch (AbandonedMutexException) { ownsSlot = true; }
        if (ownsSlot)
        {
            Replace.Reset();
            Show();
        }
        else Replace.Set();
    }

    private void Allow(object sender, RoutedEventArgs e)
    {
        allowed = true;
        Close();
    }

    private void Deny(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        timer.Stop();
        if (active == this) active = null;
        respond(allowed, ReadWrite.IsChecked == true, Remember.IsChecked == true);
        if (ownsSlot) DialogSlot.ReleaseMutex();
        base.OnClosed(e);
    }
}
