using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;

namespace Assets_Editor;

public partial class AssetChat
{
    private McpAccessWindow? accessWindow;
    private long? accessTicket;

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
