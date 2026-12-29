using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using static Assets_Editor.ChatHistory;

namespace Assets_Editor;

public partial class AssetChat : UserControl
{
    private sealed record Choice(string Id, string Label, JObject Data);
    private readonly DatEditor editor;
    private readonly ChatBridge bridge;
    private readonly ChatHistory history = new();
    private readonly Dictionary<string, Choice[]> models = [];
    private readonly HashSet<string> signedIn = [];
    private Conversation? current;
    private Message? request, reply, steering;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch elapsed = new();
    private bool ready, busy, stopping, steerReady, loading, readOnly, installing;
    private string? fastTier, details;
    private string Service => (Provider.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
    private Choice? Selected => Model.SelectedItem as Choice;
    private string ModelKey => $"{Service}/{Selected?.Id}";
    private string Account(string provider) => provider switch
    {
        "" => "",
        "codex" => CodexStatus.Caption,
        "copilot" => CopilotStatus.Caption,
        _ => apiRows[provider].Status.Text
    };
    private bool HasInput => !string.IsNullOrWhiteSpace(Input.Text) || files.Count > 0;
    private bool CanSend => signedIn.Contains(Service) && Selected != null && ready;

    internal AssetChat(DatEditor editor)
    {
        this.editor = editor;
        InitializeComponent();
        bridge = new ChatBridge(Dispatcher, Receive);
        timer.Tick += (_, _) =>
        {
            if (request == null) return;
            request.Duration = (int)elapsed.Elapsed.TotalSeconds;
            activity.Content = ActivityLabel(request);
        };
        try { history.Load(editor.IsModern); }
        catch (Exception) { readOnly = true; }
        Prompt.Text = history.Instructions;
        CreateApiAccounts();
        UpdateControls();
        DataObject.AddPastingHandler(Input, Paste);
        DataObject.AddPastingHandler(Prompt, (_, e) =>
        {
            if (e.DataObject.GetDataPresent(DataFormats.UnicodeText))
                e.FormatToApply = DataFormats.UnicodeText;
            else e.CancelCommand();
        });
        foreach (var box in new[] { Input, Prompt })
        {
            box.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, e) =>
            {
                if (!box.Selection.IsEmpty) Copy(box.Selection.Text);
                e.Handled = true;
            }));
        }
        Scroll.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, e) =>
        {
            if (!Scroll.Selection.IsEmpty) Copy(SelectedTranscript());
            e.Handled = true;
        }));
        ShowPage();
        editor.Closed += (_, _) =>
        {
            timer.Stop();
            if (request != null)
            {
                request.Steps.Add("Interrupted");
                current.Changed(request);
            }
            accessWindow?.Close();
            bridge.Dispose();
            foreach (var file in files) RemoveFile(file);
            Save();
        };
        Loaded += (_, _) => bridge.Start();
    }

    private bool Save()
    {
        if (readOnly) return false;
        try
        {
            history.Instructions = Prompt.Text;
            if (Selected != null)
            {
                history.Models[Service] = Selected.Id;
                history.Efforts[ModelKey] = Effort.SelectedItem as string;
                if (Fast.IsChecked == true) history.FastModels.Add(ModelKey);
                else history.FastModels.Remove(ModelKey);
            }
            history.Save();
            return true;
        }
        catch (Exception) { SetStatus("Could not save chat history."); return false; }
    }

    private const string QuotaMessage = "Rate or quota limit reached.";

    private void DismissQuota(object sender, RoutedEventArgs e) => QuotaNotice.Visibility = Visibility.Collapsed;

    private void SetStatus(string text, string? diagnostic = null)
    {
        Status.ToolTip = Status.Caption = readOnly ? "History unavailable. New chats will not be saved. " + text : text;
        details = diagnostic;
        Details.Visibility = string.IsNullOrWhiteSpace(details) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void CopyDetails(object sender, RoutedEventArgs e) => Copy(details);

    private void CopyMcp(object sender, RoutedEventArgs e)
    {
        if (ready) bridge.Send(new { command = "invite" });
        else SetStatus("Start the chat connection first.");
    }

    private void RevokeMcp(object sender, RoutedEventArgs e) => bridge.Send(new { command = "revoke" });
    private void DisconnectMcp(object sender, RoutedEventArgs e) => bridge.Send(new { command = "disconnect" });

    private void Refresh(object sender, RoutedEventArgs e)
    {
        UpdateSdkButtons();
        if (!ready) { bridge.Start(); return; }
        SetAccount("codex", "Checking account…");
        bridge.Send(new { command = "refresh", provider = "codex" });
        RefreshCopilot();
        if (ChatBridge.IsSdkInstalled(true))
            bridge.Send(new { command = "sdk_status", provider = "grok-build" });
        foreach (string provider in apiRows.Keys) RefreshApi(provider);
    }

    private void Login(object sender, RoutedEventArgs e) => AccountCommand(sender, "login");
    private void Logout(object sender, RoutedEventArgs e) => AccountCommand(sender, "logout");
    private void AccountCommand(object sender, string command)
    {
        string provider = (string)((Button)sender).Tag;
        if (!ready) { bridge.Start(); return; }
        SetStatus(command == "login" ? "Starting sign-in…" : "Signing out…");
        bridge.Send(new { command, provider });
    }

    private async void Setup(object sender, RoutedEventArgs e)
    {
        bool grokBuild = (string)((Button)sender).Tag == "grok-build";
        string name = grokBuild ? "Grok Build SDK" : "Copilot SDK";
        string package = grokBuild ? "cursor-sdk 1.7.0" : "Microsoft Copilot SDK 2.0.11";
        bool uninstall = ChatBridge.IsSdkInstalled(grokBuild);
        string action = uninstall ? "Uninstall" : "Install";
        string question = uninstall
            ? $"Remove {name} and its dependencies from Asset Chat? Saved keys and chat history will be kept."
            : $"Download {package}, its Python dependencies and runtime into your local user profile?";
        if (MessageBox.Show(Window.GetWindow(this), question, $"{action} {name}",
            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        installing = true;
        Preferences.IsEnabled = false;
        UpdateControls();
        string progress = uninstall ? "Uninstalling…" : "Installing…";
        SetStatus($"{name} · {progress}");
        if (grokBuild) grokBuildSdk.Text = progress;
        try
        {
            accessWindow?.Close();
            ready = false;
            signedIn.Clear();
            UpdateProviders();
            pendingKeys.Clear();
            models.Clear();
            quotas.Clear();
            ShowLimits();
            SetModels();
            await bridge.StopAsync();
            if (uninstall) await ChatBridge.UninstallSdk(grokBuild);
            else await ChatBridge.InstallSdk(grokBuild);
        }
        catch (Exception ex)
        {
            if (grokBuild) grokBuildSdk.Text = ex.Message;
            SetStatus(ex.Message);
        }
        finally
        {
            UpdateSdkButtons();
            installing = false;
            Preferences.IsEnabled = true;
            UpdateControls();
            if (editor.IsLoaded) bridge.Start();
        }
    }

    private void ProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (bridge == null) return;
        QuotaNotice.Visibility = Visibility.Collapsed;
        if (!updatingProviders && Service.Length > 0) history.Provider = Service;
        ShowLimits();
        SetModels();
        SetStatus(Account(Service));
        ShowQueue();
    }

    private void SetModels()
    {
        loading = true;
        var choices = models.GetValueOrDefault(Service) ?? [];
        Model.ItemsSource = choices;
        Model.SelectedItem = choices.FirstOrDefault(c => c.Id == history.Models.GetValueOrDefault(Service))
            ?? choices.FirstOrDefault(c => (bool?)c.Data["isDefault"] == true) ?? choices.FirstOrDefault();
        loading = false;
        SetEfforts();
    }

    private void ModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!loading) SetEfforts();
    }

    private void SetEfforts()
    {
        var data = Selected?.Data;
        var efforts = (data?["supportedReasoningEfforts"] as JArray ?? [])
            .Select(t => (string)t["reasoningEffort"]).ToArray();
        Effort.ItemsSource = efforts;
        Effort.SelectedItem = efforts.FirstOrDefault(x => x == history.Efforts.GetValueOrDefault(ModelKey))
            ?? efforts.FirstOrDefault(x => x == (string)data?["defaultReasoningEffort"]) ?? efforts.FirstOrDefault();
        fastTier = (data?["serviceTiers"] as JArray ?? []).Concat(data?["additionalSpeedTiers"] as JArray ?? [])
            .Select(t => t is JObject ? (string)t["id"] : (string)t).FirstOrDefault(t => t is "fast" or "priority");
        Fast.IsChecked = fastTier != null && history.FastModels.Contains(ModelKey);
        UpdateControls();
    }

    private void UpdateControls()
    {
        if (bridge == null) return;
        Options.IsEnabled = Settings.IsEnabled = !busy && steering == null && pendingId == null;
        Provider.IsEnabled = signedIn.Count > 0;
        Input.IsEnabled = signedIn.Count > 0;
        Input.Visibility = Input.IsEnabled ? Visibility.Visible : Visibility.Hidden;
        SignInHint.Visibility = Input.IsEnabled ? Visibility.Collapsed : Visibility.Visible;
        ApprovalMode.IsEnabled = pendingId == null;
        Back.IsEnabled = !busy && steering == null && !installing;
        Model.IsEnabled = Model.Items.Count > 0;
        Effort.IsEnabled = Effort.Items.Count > 0;
        Fast.IsEnabled = fastTier != null;
        Send.Content = !busy ? "Send" : HasInput && (Service is "codex" or "copilot") ? "Steer" : "Stop";
        Send.IsEnabled = busy ? !stopping : pendingId == null && steering == null && HasInput && CanSend;
    }

    private void Receive(JObject data)
    {
        string kind = (string)data["event"], text = (string)data["text"] ?? "";
        string provider = (string)data["provider"] ?? Service;
        switch (kind)
        {
            case "mcp_request":
                McpStatus.Text = "";
                RequestMcpAccess(data);
                break;
            case "mcp_cancel":
                if (accessTicket == (long)data["id"]) accessWindow?.Close();
                break;
            case "mcp_agents":
                ShowMcpAgents((JArray)data["agents"]);
                break;
            case "mcp_error":
                McpStatus.Text = text;
                SetStatus(text);
                break;
            case "mcp_cooldown":
                McpStatus.Text = "Too many rejected requests. New connections are paused for 10 seconds.";
                break;
            case "invite":
                data["config"]["systemPrompt"] = Prompt.Text;
                McpStatus.Text = "MCP configuration copied.";
                SetStatus(McpStatus.Text);
                Copy(data["config"].ToString());
                break;
            case "guest":
                Guest.Visibility = (bool)data["connected"] ? Visibility.Visible : Visibility.Collapsed;
                if ((bool?)data["disconnected"] == true && historySession == (long)data["session"])
                    accessWindow?.Close();
                if ((bool?)data["disconnected"] == true && externalReview && reviewSession == (long)data["session"])
                    ClearReview();
                SetStatus((bool)data["connected"] ? "External MCP client connected." : "External MCP access ended.");
                break;
            case "ready":
                ready = true;
                ConfigureMcp();
                Refresh(this, null);
                break;
            case "offline":
                ready = false;
                accessWindow?.Close();
                ClearReview();
                Guest.Visibility = Visibility.Collapsed;
                signedIn.Clear();
                UpdateProviders();
                pendingKeys.Clear();
                quotas.Clear();
                ShowLimits();
                models.Clear();
                steering = null;
                if (busy) Finish(text);
                SetModels();
                CodexStatus.Caption = text;
                SetAccount("copilot", text);
                foreach (string id in apiRows.Keys) SetAccount(id, text);
                SetStatus(text);
                break;
            case "limits":
                quotas[provider] = (JArray)data["rows"];
                if (provider == Service) ShowLimits();
                break;
            case "sdk_status" when provider == "grok-build":
                grokBuildSdk.Text = text;
                break;
            case "login_progress" when pendingKeys.ContainsKey(provider):
                SetAccount(provider, text);
                break;
            case "account":
                if (provider == "grok-build")
                {
                    string diagnostic = (string)data["details"];
                    grokBuildDetails.Tag = diagnostic;
                    grokBuildDetails.Visibility = string.IsNullOrEmpty(diagnostic) ? Visibility.Collapsed : Visibility.Visible;
                }
                if ((bool?)data["signedIn"] == true) signedIn.Add(provider);
                else signedIn.Remove(provider);
                if (!signedIn.Contains(provider)) quotas.Remove(provider);
                if (provider == Service) ShowLimits();
                if (provider == "codex")
                {
                    CodexLogin.Content = signedIn.Contains(provider) ? "Switch account" : "Sign in";
                    CodexLogout.Visibility = signedIn.Contains(provider) ? Visibility.Visible : Visibility.Collapsed;
                }
                else if (pendingKeys.Remove(provider, out var key) && (bool?)data["accepted"] == true)
                {
                    text = SaveKey(provider, key, text);
                    if (provider == "copilot")
                    {
                        foreach (var conversation in history.Conversations.Where(c => c.Provider == provider))
                            conversation.Session = null;
                        Save();
                    }
                }
                SetAccount(provider, text);
                UpdateProviders();
                if (!busy && (Service == provider || Preferences.IsVisible))
                {
                    if (text == QuotaMessage && !Preferences.IsVisible)
                        QuotaNotice.Visibility = Visibility.Visible;
                    else SetStatus(text);
                }
                break;
            case "models":
                models[provider] = data["models"].OfType<JObject>().Select(m =>
                    new Choice((string)m["model"], (string)(m["displayName"] ?? m["model"]), m)).ToArray();
                if (Service == provider) SetModels();
                ShowQueue();
                break;
            case "loginUrl":
                if (Uri.TryCreate((string)data["url"], UriKind.Absolute, out var url) &&
                    url.Scheme == "https" && url.IsDefaultPort && url.UserInfo == "" &&
                    (provider == "copilot" ? url.Host == "github.com" :
                        url.Host is "auth.openai.com" or "login.openai.com" or "chatgpt.com"))
                {
                    SetStatus("Complete sign-in in your browser.");
                    try { Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true }); }
                    catch (Exception) { SetStatus("Could not open the sign-in page."); }
                }
                else SetStatus("Blocked unexpected sign-in address.");
                break;
            case "notice":
                if (provider == Service || Preferences.IsVisible) SetStatus(text, (string)data["details"]);
                SetAccount(provider, text);
                break;
            case "title":
                var chat = history.Conversations.FirstOrDefault(c => c.Id.ToString() == (string)data["conversation"]);
                if (chat == null) return;
                chat.Title = text;
                if (Preferences.Visibility != Visibility.Visible)
                {
                    if (current == null) ShowPage();
                    else if (chat == current) Heading.Caption = text;
                }
                Save();
                break;
            case "session" when busy:
                current.Session = (string)data["id"];
                Save();
                break;
            case "steerReady":
                steerReady = true;
                ShowQueue();
                break;
            case "steerAccepted": case "steerResult":
                if (steering?.Id.ToString() != (string)data["id"]) break;
                if (!string.IsNullOrEmpty((string)data["error"])) SetStatus((string)data["error"]);
                else if (current.Queue.Remove(steering))
                {
                    steering.Author = "You (Steer)";
                    current.Add(steering);
                    AddMessage(steering);
                    Save();
                }
                if (kind == "steerResult") steering = null;
                ShowQueue();
                break;
            case "activity" when busy:
                Step((string)data["phase"] switch
                {
                    "plan" => "Updating plan",
                    "compacting" => "Compacting conversation…",
                    "compacted" => "Conversation compacted",
                    "compactFailed" => "Could not compact conversation. Continuing with the current context.",
                    _ => "Thinking…"
                });
                break;
            case "tool": HandleTool(data); break;
            case "toolCancelled":
                if (historySession != null && accessTicket == (long)data["id"]) accessWindow?.Close();
                if ((long?)data["id"] == pendingId) ClearReview();
                break;
            case "delta" when busy: AppendReply(text, false); break;
            case "messageEnd" when busy: AppendReply(text, true); break;
            case "finished" when busy:
                if (data["turnTokenUsage"] is JObject usage)
                    Step($"Tokens · {usage["input"]} in · {usage["output"]} out · {usage["total"]} total");
                Finish(text, (string)data["details"]);
                break;
        }
        UpdateControls();
    }

    private void InputChanged(object sender, TextChangedEventArgs e) => UpdateControls();
    private void InputKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Up or Key.Down)
        {
            int direction = e.Key == Key.Up ? -1 : 1;
            Input.CaretPosition.GetLineStartPosition(direction, out int moved);
            if (moved == 0)
            {
                var point = direction < 0 ? Input.Document.ContentStart : Input.Document.ContentEnd;
                Input.Selection.Select(point, point);
                e.Handled = true;
            }
        }
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            if (HasInput && Send.IsEnabled) Compose();
        }
    }

    private void SendClick(object sender, RoutedEventArgs e)
    {
        if (HasInput && (!busy || Service is "codex" or "copilot")) Compose();
        else if (busy)
        {
            stopping = true;
            if (pendingId != null) RejectClick(this, null);
            bridge.Send(new { command = "stop" });
            UpdateControls();
            SetStatus("Stopping…");
        }
    }

    private void Compose()
    {
        var message = new Message { Author = "You", Text = Input.Text, Files = [.. files] };
        if (busy)
        {
            current.Queue.Add(message);
            Save();
            ShowQueue();
        }
        else if (!Submit(message)) return;
        files.Clear();
        ShowFiles();
        Input.Text = "";
        Input.Focus();
    }

    private bool Submit(Message message)
    {
        bool steer = busy;
        if (!CanSend || steering != null || (steer && (!steerReady || stopping))) return false;
        object[] attachments;
        try
        {
            attachments = message.Files.Select(f => (object)new
            {
                id = f.Id, name = f.Name, kind = f.Kind, size = f.Size,
                imagePng = f.Kind == "image" ? Convert.ToBase64String(history.Read(f)) : null
            }).ToArray();
        }
        catch (Exception) { SetStatus("Attachment is unreadable. Remove it and attach again."); return false; }
        bool fresh = current == null;
        if (fresh)
        {
            string title = message.Text.Trim().ReplaceLineEndings(" ");
            if (title.Length == 0) title = message.Files[0].Name;
            current = new Conversation { Title = title.Length > 55 ? title[..52] + "…" : title };
            history.Conversations.Insert(0, current);
            ShowPage();
        }
        string session = current.Provider == Service && current.Instructions == Prompt.Text ? current.Session ?? "" : "";
        int count = Math.Min(current.Index.Count, session == "" ? 28 : 4);
        Message[] recent;
        try { recent = current.ReadRange(history, current.Index.Count - count, count); }
        catch (Exception) { SetStatus("Could not read recent chat messages."); return false; }
        var context = new
        {
            editor = editor.ChatContext(),
            history = recent.Select(m =>
                new { m.Author, text = m.Text.Length > 3000 ? m.Text[..3000] : m.Text,
                    files = m.Files.Select(f => new { f.Id, f.Name }) }).ToArray()
        };
        if (steer) steering = message;
        else
        {
            current.Session = session;
            current.Instructions = Prompt.Text;
            current.Provider = Service;
            current.Queue.Remove(message);
            message.Time = DateTime.Now;
            message.Info = string.Join(" · ", new[] { Selected.Label, Effort.SelectedItem as string,
                Fast.IsChecked == true ? "Fast" : null }.Where(x => !string.IsNullOrEmpty(x)));
            current.Add(message);
            QuotaNotice.Visibility = Visibility.Collapsed;
            request = message;
            busy = true;
            reply = null;
            AddMessage(request);
            elapsed.Restart();
            timer.Start();
            Step("Working…");
            Save();
        }
        bridge.Send(new
        {
            command = steer ? "steer" : "send", text = message.Text, id = message.Id, attachments, context,
            model = Selected.Id, effort = Effort.SelectedItem, tier = Fast.IsChecked == true ? fastTier : "",
            provider = Service, session, conversation = current.Id, systemPrompt = Prompt.Text,
            generateTitle = fresh && !string.IsNullOrWhiteSpace(message.Text)
        });
        ShowQueue();
        UpdateControls();
        Scroll.ScrollToEnd();
        return true;
    }

    private void Finish(string error, string? diagnostic = null)
    {
        bool next = !stopping && error.Length == 0;
        timer.Stop();
        request.Duration = (int)elapsed.Elapsed.TotalSeconds;
        Step(next ? "Completed" : stopping ? "Stopped" : "Interrupted");
        busy = stopping = steerReady = false;
        request = reply = null;
        if (pendingId != null && ready) RejectClick(this, null);
        else ClearReview();
        bool quota = error.Equals(QuotaMessage, StringComparison.OrdinalIgnoreCase);
        QuotaNotice.Visibility = quota ? Visibility.Visible : Visibility.Collapsed;
        SetStatus(quota || error.Length == 0 ? Account(Service) : error, diagnostic);
        Save();
        ShowQueue();
        if (next && current.Provider == Service && current.Queue.FirstOrDefault() is { } queued) Submit(queued);
    }
}
