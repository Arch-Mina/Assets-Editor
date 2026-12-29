using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Assets_Editor;

public partial class AssetChat
{
    private sealed record ApiRow(PasswordBox Key, Button Login, Button Logout, TextBlock Status);
    private readonly Dictionary<string, ApiRow> apiRows = [];
    private readonly Button grokBuildSetup = new() { Tag = "grok-build", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock grokBuildSdk = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button grokBuildDetails = new() { Content = "Copy details", Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, string> pendingKeys = [];
    private static string KeyPath(string provider) => Path.Combine(ChatBridge.Root, provider + ".key");

    private readonly List<ComboBoxItem> providers = [];
    private bool updatingProviders;

    private void SelectProvider(string provider)
    {
        Provider.SelectedItem = Provider.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => (string)item.Tag == provider) ?? Provider.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }

    private void UpdateProviders()
    {
        var preferred = history.Provider;
        var selected = Service;
        var available = providers.Where(item => signedIn.Contains((string)item.Tag)).ToArray();
        if (Provider.Items.Cast<ComboBoxItem>().SequenceEqual(available)) return;

        updatingProviders = true;
        try
        {
            Provider.Items.Clear();
            foreach (var item in available) Provider.Items.Add(item);
            if (signedIn.Contains(preferred)) SelectProvider(preferred);
            else SelectProvider(signedIn.Contains(selected) ? selected : current?.Provider ?? "");
        }
        finally { updatingProviders = false; }
    }

    private static readonly Dictionary<string, (string Terms, string Privacy)> Policies = new()
    {
        ["codex"] = ("https://openai.com/policies/terms-of-use/", "https://openai.com/policies/privacy-policy/"),
        ["copilot"] = ("https://docs.github.com/en/site-policy/github-terms/github-terms-for-additional-products-and-features#github-copilot",
                       "https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement"),
        ["openai"] = ("https://openai.com/policies/services-agreement/", "https://openai.com/policies/privacy-policy/"),
        ["anthropic"] = ("https://www.anthropic.com/legal/commercial-terms", "https://www.anthropic.com/legal/privacy"),
        ["google"] = ("https://ai.google.dev/gemini-api/terms", "https://policies.google.com/privacy"),
        ["grok"] = ("https://spacexsi.com/legal/terms-of-service-enterprise", "https://spacexsi.com/legal/privacy-policy"),
        ["grok-build"] = ("https://cursor.com/terms-of-service", "https://cursor.com/privacy"),
        ["deepseek"] = ("https://cdn.deepseek.com/policies/en-US/deepseek-open-platform-terms-of-service.html",
                        "https://cdn.deepseek.com/policies/en-US/deepseek-privacy-policy.html")
    };

    private void AddPolicyLinks(WrapPanel panel, string provider)
    {
        var policy = Policies[provider];
        panel.Children.Add(PolicyLink("Terms of service", policy.Terms));
        panel.Children.Add(PolicyLink("Privacy policy", policy.Privacy));
    }

    private TextBlock PolicyLink(string text, string url)
    {
        var link = new Hyperlink(new Run(text)) { ToolTip = url };
        link.SetResourceReference(TextElement.ForegroundProperty, "EditorAccent");
        link.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception) { SetStatus("Could not open the link."); }
        };
        return new TextBlock(link) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    }

    private void CreateApiAccounts()
    {
        UpdateSdkButtons();
        AddPolicyLinks(CodexAccount, "codex");
        AddPolicyLinks(CopilotAccount, "copilot");
        providers.AddRange(Provider.Items.OfType<ComboBoxItem>());
        Provider.Items.Clear();
        foreach (var item in providers)
        {
            string provider = (string)item.Tag;
            if (provider is "codex" or "copilot") continue;

            var separator = new Border();
            separator.SetResourceReference(StyleProperty, "AccountSeparator");
            ApiAccounts.Children.Add(separator);
            ApiAccounts.Children.Add(new TextBlock
            {
                Text = (string)item.Content, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4)
            });
            var key = new PasswordBox
            {
                MaxLength = 512, AllowDrop = false, Padding = new Thickness(4),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            key.SetResourceReference(StyleProperty, "EditorInput");
            key.SetResourceReference(PasswordBox.CaretBrushProperty, "MaterialDesignBody");
            key.SetResourceReference(PasswordBox.SelectionBrushProperty, "EditorAccent");

            var login = new Button { Content = "Sign in", IsEnabled = false };
            var logout = new Button { Content = "Sign out", Visibility = Visibility.Collapsed };
            login.Click += (_, _) => ApiSignIn(provider);
            logout.Click += (_, _) => ApiSignOut(provider);
            var panel = new DockPanel();
            foreach (var button in new[] { logout, login })
            {
                button.SetResourceReference(StyleProperty, "ChatAction");
                DockPanel.SetDock(button, Dock.Right);
                panel.Children.Add(button);
            }
            panel.Children.Add(key);
            ApiAccounts.Children.Add(panel);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0) };
            var account = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            account.Children.Add(status);
            AddPolicyLinks(account, provider);
            ApiAccounts.Children.Add(account);
            if (provider == "grok-build")
            {
                grokBuildSetup.SetResourceReference(StyleProperty, "ChatAction");
                grokBuildSetup.Click += Setup;
                var sdkPanel = new WrapPanel();
                sdkPanel.Children.Add(grokBuildSetup);
                sdkPanel.Children.Add(grokBuildSdk);
                ApiAccounts.Children.Add(sdkPanel);
                grokBuildDetails.SetResourceReference(StyleProperty, "ChatAction");
                grokBuildDetails.Click += (_, _) => Copy((string)grokBuildDetails.Tag);
                account.Children.Add(grokBuildDetails);
            }
            apiRows.Add(provider, new ApiRow(key, login, logout, status));
        }
    }

    private void UpdateSdkButtons()
    {
        CopilotSetup.Content = ChatBridge.IsSdkInstalled(false) ? "Uninstall Copilot SDK" : "Install Copilot SDK";
        grokBuildSetup.Content = ChatBridge.IsSdkInstalled(true) ? "Uninstall Grok Build SDK" : "Install Grok Build SDK";
    }

    private void SetAccount(string provider, string text)
    {
        if (provider == "codex") CodexStatus.Caption = text;
        else if (provider == "copilot")
        {
            CopilotStatus.Caption = text;
            CopilotLogin.IsEnabled = ready && ChatBridge.IsSdkInstalled(false) && !pendingKeys.ContainsKey(provider);
            CopilotLogin.Visibility = signedIn.Contains(provider) ? Visibility.Collapsed : Visibility.Visible;
            CopilotUseToken.IsEnabled = CopilotLogin.IsEnabled;
            CopilotUseToken.Content = signedIn.Contains(provider) ? "Change token" : "Use token";
            CopilotLogout.Visibility = signedIn.Contains(provider) || File.Exists(KeyPath(provider))
                ? Visibility.Visible : Visibility.Collapsed;
            CopilotLogout.IsEnabled = ready && !pendingKeys.ContainsKey(provider);
        }
        else
        {
            var row = apiRows[provider];
            row.Status.Text = text;
            row.Login.IsEnabled = ready && !pendingKeys.ContainsKey(provider) &&
                (provider != "grok-build" || ChatBridge.IsSdkInstalled(true));
            row.Login.Content = signedIn.Contains(provider) ? "Change key" : "Sign in";
            row.Logout.Visibility = File.Exists(KeyPath(provider)) || signedIn.Contains(provider)
                ? Visibility.Visible : Visibility.Collapsed;
            row.Logout.IsEnabled = ready && !pendingKeys.ContainsKey(provider);
        }
    }

    private static string CopilotDisconnected => Path.Combine(ChatBridge.Root, "copilot.disconnected");

    private void RefreshCopilot()
    {
        if (pendingKeys.ContainsKey("copilot")) return;
        if (!ChatBridge.IsSdkInstalled(false))
        {
            SetAccount("copilot", "Install Copilot SDK to connect.");
            return;
        }
        if (File.Exists(CopilotDisconnected))
        {
            SetAccount("copilot", "Disconnected from Asset Chat.");
            return;
        }
        string? key = null;
        if (!signedIn.Contains("copilot") && File.Exists(KeyPath("copilot")))
        {
            try { key = Encoding.UTF8.GetString(ChatHistory.Read(KeyPath("copilot"))); }
            catch (Exception) { SetAccount("copilot", "Could not read the saved token."); return; }
            if (string.IsNullOrWhiteSpace(key))
            {
                SetAccount("copilot", "Invalid saved token.");
                return;
            }
        }
        SetAccount("copilot", "Checking account…");
        bridge.Send(new { command = "refresh", provider = "copilot", key });
    }

    private void SignInCopilot(object sender, RoutedEventArgs e)
    {
        CopilotToken.Clear();
        pendingKeys["copilot"] = "";
        SetAccount("copilot", "Starting browser sign-in…");
        bridge.Send(new { command = "login", provider = "copilot" });
    }

    private void ConnectCopilot(object sender, RoutedEventArgs e)
    {
        var token = CopilotToken.Password.Trim();
        CopilotToken.Clear();
        if (token.Length == 0)
        {
            SetAccount("copilot", "Enter a GitHub token.");
            return;
        }
        if (token.Any(c => c < 33 || c > 126))
        {
            SetAccount("copilot", "Enter a valid GitHub token.");
            return;
        }
        CheckKey("copilot", token);
    }

    private void DisconnectCopilot(object sender, RoutedEventArgs e)
    {
        CopilotToken.Clear();
        try
        {
            File.WriteAllText(CopilotDisconnected, "");
            File.Delete(KeyPath("copilot"));
        }
        catch (Exception) { SetAccount("copilot", "Could not update local Copilot settings."); return; }
        signedIn.Remove("copilot");
        UpdateProviders();
        foreach (var chat in history.Conversations.Where(c => c.Provider == "copilot")) chat.Session = null;
        Save();
        bridge.Send(new { command = "logout", provider = "copilot" });
        SetAccount("copilot", "Disconnecting…");
        UpdateControls();
    }

    private void RefreshApi(string provider)
    {
        if (pendingKeys.ContainsKey(provider) || signedIn.Contains(provider)) return;
        if (provider == "grok-build" && !ChatBridge.IsSdkInstalled(true))
        {
            grokBuildSdk.Text = "";
            SetAccount(provider, "Install Grok Build SDK to sign in.");
            return;
        }
        try
        {
            var path = KeyPath(provider);
            if (File.Exists(path)) CheckKey(provider, Encoding.UTF8.GetString(ChatHistory.Read(path)));
            else SetAccount(provider, "Enter an API key to sign in.");
        }
        catch (Exception) { SetAccount(provider, "Could not read the saved key."); }
    }

    private void ApiSignIn(string provider)
    {
        string key = apiRows[provider].Key.Password.Trim();
        apiRows[provider].Key.Clear();
        if (key.Length == 0 || key.Any(c => c < 33 || c > 126))
        {
            SetAccount(provider, "Enter a valid API key.");
            return;
        }
        CheckKey(provider, key);
    }

    private void CheckKey(string provider, string key)
    {
        pendingKeys[provider] = key;
        if (provider == "grok-build")
        {
            grokBuildDetails.Visibility = Visibility.Collapsed;
            SetAccount(provider, "Starting Grok Build SDK…");
        }
        else SetAccount(provider, provider == "copilot" ? "Checking account…" : "Checking API key…");
        bridge.Send(new { command = "login", provider, key });
    }

    private static string SaveKey(string provider, string key, string status)
    {
        try
        {
            if (key.Length > 0) ChatHistory.Write(KeyPath(provider), Encoding.UTF8.GetBytes(key));
            else File.Delete(KeyPath(provider));
            if (provider == "copilot") File.Delete(CopilotDisconnected);
            return status;
        }
        catch (Exception) { return status + " Could not update the saved key."; }
    }

    private void ApiSignOut(string provider)
    {
        apiRows[provider].Key.Clear();
        try { File.Delete(KeyPath(provider)); }
        catch (Exception) { SetAccount(provider, "Could not remove the saved key."); return; }
        signedIn.Remove(provider);
        UpdateProviders();
        bridge.Send(new { command = "logout", provider = provider });
        SetAccount(provider, "Signing out…");
        UpdateControls();
    }
}
