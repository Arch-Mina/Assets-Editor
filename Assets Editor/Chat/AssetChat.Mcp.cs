using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;

namespace Assets_Editor;

public partial class AssetChat
{
    private McpAccessWindow? accessWindow;
    private long? accessTicket;
    private long? historySession;

    private void RequestHistoryAccess(JObject data, JObject args)
    {
        long ticket = (long)data["id"];
        string quote = (string)args["userRequest"];
        string query = (string)args["query"];
        if (string.IsNullOrWhiteSpace(quote) || quote.Length > 1000 ||
            string.IsNullOrWhiteSpace(query) || query.Length > 256)
            throw new ArgumentException("Provide the explicit user request and a search phrase.");
        if (accessWindow != null || busy || pendingId != null)
            throw new InvalidOperationException("The editor is busy. History access was not granted.");
        if (!history.Conversations.Any(c => c.Index.Count > 0))
            throw new InvalidOperationException("No chat history available.");

        accessTicket = ticket;
        historySession = (long)data["session"];
        accessWindow = new McpAccessWindow(editor, (string)data["agent"], history.ProjectName,
            (allow, _, _) =>
            {
                var chat = accessWindow?.SelectedConversation;
                accessWindow = null;
                accessTicket = historySession = null;
                if (!ready) return;
                if (!allow || chat == null || !history.Conversations.Contains(chat) || busy)
                {
                    bridge.Send(new { command = "reply", id = ticket, error = "History access denied. Do not retry." });
                    return;
                }
                try
                {
                    var result = chat.Search(history, query, chat.Index.Count + 1, false, null);
                    bridge.Send(new { command = "reply", id = ticket, result });
                }
                catch (Exception)
                {
                    bridge.Send(new { command = "reply", id = ticket, error = "Could not read conversation history." });
                }
            });
        accessWindow.ConfigureHistory(history.Conversations.Where(c => c.Index.Count > 0), quote, query);
        accessWindow.RequestAccess();
    }

    private void ConfigureMcp()
    {
        if (string.IsNullOrEmpty(history.ProjectName))
        {
            McpStatus.Text = "Open a project to enable MCP access.";
            return;
        }
        var name = Regex.Replace(history.ProjectName, "[^a-zA-Z0-9_-]", "-").Trim('-');
        if (name.Length == 0) name = "project";
        if (name.Length > 40) name = name[..40];
        bridge.Send(new { command = "mcp_project", directory = history.McpDirectory, project = name });
    }

    private void RequestMcpAccess(JObject data)
    {
        long ticket = (long)data["id"];
        accessWindow?.Close();
        accessTicket = ticket;
        accessWindow = new McpAccessWindow(editor, (string)data["name"], history.ProjectName,
            (allow, write, remember) =>
            {
                accessWindow = null;
                accessTicket = null;
                if (ready) bridge.Send(new { command = "mcp_decision", id = ticket, allow, write, remember });
            });
        accessWindow.RequestAccess();
    }

    private void ShowMcpAgents(JArray agents)
    {
        McpAgents.Children.Clear();
        if (agents.Count == 0)
        {
            McpAgents.Children.Add(new TextBlock { Text = "No remembered agents.", Opacity = .75 });
            return;
        }
        foreach (var agent in agents)
        {
            string id = (string)agent["id"];
            string access = (bool)agent["write"] ? "Read and write" : "Read only";
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var remove = ActionButton("Remove access", () => bridge.Send(new { command = "revoke", agent = id }));
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(new TextBlock
            {
                Text = $"{agent["name"]} · {access}", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
            });
            McpAgents.Children.Add(row);
        }
    }
}
