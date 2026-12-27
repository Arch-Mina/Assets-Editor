using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;

namespace Assets_Editor;

public partial class AssetChat
{
    private readonly Dictionary<string, JArray> quotas = [];

    private void ShowLimits()
    {
        Limits.Children.Clear();
        if (!signedIn.Contains(Service)) return;
        if (!quotas.TryGetValue(Service, out var rows) || rows.Count == 0)
        {
            Limits.Children.Add(new TextBlock { Text = "—", ToolTip = "Usage limits unavailable" });
            return;
        }

        foreach (var row in rows)
        {
            string kind = (string)row["kind"];
            int minutes = (int?)row["minutes"] ?? 0;
            string period = minutes switch
            {
                10080 => "Weekly",
                1440 => "Daily",
                > 0 when minutes % 60 == 0 => $"{minutes / 60}h",
                > 0 => $"{minutes} min",
                _ => kind switch
                {
                    "primary" => "Primary",
                    "secondary" => "Secondary",
                    "premium_interactions" => "Premium requests",
                    "chat" => "Chat requests",
                    "completions" => "Code completions",
                    _ => kind.Replace('_', ' ')
                }
            };
            bool unlimited = (bool?)row["unlimited"] == true;
            double remaining = Math.Clamp((double?)row["remaining"] ?? 0, 0, 100);
            string label = unlimited ? "∞" : $"{remaining:0.#}%";
            string tip = $"{(Service == "codex" ? "Codex" : "GitHub Copilot")} · {period} limit\n" +
                (unlimited ? "Unlimited" : $"{label} remaining");
            if (!unlimited && (int?)row["total"] > 0)
                tip += $"\n{row["used"]} / {row["total"]} used";
            if (row["reset"]?.Type == JTokenType.Integer && (long)row["reset"] is > 0 and <= 253402300799)
                tip += $"\nResets {DateTimeOffset.FromUnixTimeSeconds((long)row["reset"]).LocalDateTime:g}";
            else if (DateTimeOffset.TryParse(row["reset"]?.ToString(), out var reset))
                tip += $"\nResets {reset.LocalDateTime:g}";

            var indicator = new StackPanel { Margin = new Thickness(4, 0, 4, 0), ToolTip = tip };
            indicator.Children.Add(new TextBlock { Text = label, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
            indicator.Children.Add(new ProgressBar { Width = 38, Height = 4, Maximum = 100, Value = unlimited ? 100 : remaining });
            Limits.Children.Add(indicator);
        }
    }
}
