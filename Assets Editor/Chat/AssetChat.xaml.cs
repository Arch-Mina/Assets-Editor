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
    private string Service => Provider.SelectedIndex == 1 ? "copilot" : "codex";
    private Choice? Selected => Model.SelectedItem as Choice;
    private string ModelKey => $"{Service}/{Selected?.Id}";
    private TextBlock Account(string provider) => provider == "copilot" ? CopilotStatus : CodexStatus;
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
        Provider.SelectedIndex = history.Provider == "copilot" ? 1 : 0;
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
            if (request != null) request.Steps.Add("Interrupted");
            bridge.Dispose();
            foreach (var file in files) RemoveFile(file);
            Save();
        };
        Loaded += (_, _) => bridge.Start();
    }

    private void Save()
    {
        if (readOnly) return;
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
        }
        catch (Exception) { SetStatus("Could not save chat history."); }
    }

    private void SetStatus(string text, string? diagnostic = null)
    {
        Status.ToolTip = Status.Text = readOnly ? "History unavailable. New chats will not be saved. " + text : text;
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

    private void Refresh(object sender, RoutedEventArgs e)
    {
        if (!ready) { bridge.Start(); return; }
        foreach (var provider in new[] { "codex", "copilot" })
        {
            Account(provider).Text = "Checking account…";
            bridge.Send(new { command = "refresh", provider });
        }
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
        if (MessageBox.Show(Window.GetWindow(this),
            "Download Microsoft Copilot SDK 2.0.11, its Python dependencies and runtime into your local user profile?",
            "Install Copilot SDK", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        installing = true;
        Preferences.IsEnabled = false;
        UpdateControls();
        SetStatus("Installing Copilot SDK…");
        try
        {
            await ChatBridge.InstallCopilot();
            bridge.Dispose();
            ready = false;
            signedIn.Clear();
            if (editor.IsLoaded) bridge.Start();
        }
        catch (Exception ex) { SetStatus(ex.Message); }
        finally
        {
            installing = false;
            Preferences.IsEnabled = true;
            UpdateControls();
        }
    }

    private void ProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (bridge == null) return;
        history.Provider = Service;
        ShowLimits();
        SetModels();
        SetStatus(Account(Service).Text);
        if (ready && !models.ContainsKey(Service)) bridge.Send(new { command = "refresh", provider = Service });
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
        ApprovalMode.IsEnabled = pendingId == null;
        Back.IsEnabled = !busy && steering == null && !installing;
        Model.IsEnabled = Model.Items.Count > 0;
        Effort.IsEnabled = Effort.Items.Count > 0;
        Fast.IsEnabled = fastTier != null;
        Send.Content = busy ? HasInput ? "Steer" : "Stop" : "Send";
        Send.IsEnabled = busy ? !stopping : pendingId == null && steering == null && HasInput && CanSend;
    }

    private void Receive(JObject data)
    {
        string kind = (string)data["event"], text = (string)data["text"] ?? "";
        string provider = (string)data["provider"] ?? Service;
        switch (kind)
        {
            case "invite":
                data["config"]["systemPrompt"] = Prompt.Text;
                SetStatus("MCP configuration copied. The invitation expires in two minutes.");
                Copy(data["config"].ToString());
                break;
            case "guest":
                Guest.Visibility = (bool)data["connected"] ? Visibility.Visible : Visibility.Collapsed;
                if (!(bool)data["connected"] && externalReview) ClearReview();
                SetStatus((bool)data["connected"] ? "External MCP client connected." : "External MCP access ended.");
                break;
            case "ready":
                ready = true;
                Refresh(this, null);
                break;
            case "offline":
                ready = false;
                ClearReview();
                Guest.Visibility = Visibility.Collapsed;
                signedIn.Clear();
                quotas.Clear();
                ShowLimits();
                models.Clear();
                steering = null;
                if (busy) Finish(text);
                SetModels();
                CodexStatus.Text = CopilotStatus.Text = text;
                SetStatus(text);
                break;
            case "limits":
                quotas[provider] = (JArray)data["rows"];
                if (provider == Service) ShowLimits();
                break;
            case "account":
                if ((bool?)data["signedIn"] == true) signedIn.Add(provider);
                else signedIn.Remove(provider);
                if (!signedIn.Contains(provider)) quotas.Remove(provider);
                if (provider == Service) ShowLimits();
                (provider == "copilot" ? CopilotLogin : CodexLogin).Content =
                    signedIn.Contains(provider) ? "Switch account" : "Sign in";
                (provider == "copilot" ? CopilotLogout : CodexLogout).Visibility =
                    signedIn.Contains(provider) ? Visibility.Visible : Visibility.Collapsed;
                Account(provider).Text = text;
                if (!busy && (Service == provider || Preferences.IsVisible)) SetStatus(text);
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
                Account(provider).Text = text;
                break;
            case "title":
                var chat = history.Conversations.FirstOrDefault(c => c.Id.ToString() == (string)data["conversation"]);
                if (chat == null) return;
                chat.Title = text;
                if (Preferences.Visibility != Visibility.Visible)
                {
                    if (current == null) ShowPage();
                    else if (chat == current) Heading.Text = text;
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
                    current.Messages.Add(steering);
                    AddMessage(steering);
                    Save();
                }
                if (kind == "steerResult") steering = null;
                ShowQueue();
                break;
            case "activity" when busy:
                Step((string)data["phase"] == "plan" ? "Updating plan" : "Thinking…");
                break;
            case "tool": HandleTool(data); break;
            case "toolCancelled":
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
        if (HasInput) Compose();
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
        var context = new
        {
            editor = editor.ChatContext(),
            history = current.Messages.TakeLast(session == "" ? 28 : 4).Select(m =>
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
            current.Messages.Add(message);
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
        SetStatus(error.Length > 0 ? error : Account(Service).Text, diagnostic);
        Save();
        ShowQueue();
        if (next && current.Queue.FirstOrDefault() is { } queued) Submit(queued);
    }
}
