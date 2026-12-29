using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using MaterialDesignThemes.Wpf;
using Microsoft.Win32;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static Assets_Editor.ChatHistory;

namespace Assets_Editor;

public partial class AssetChat
{
    private readonly List<Attachment> files = [];
    private const int FileLimit = 5 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private void AttachClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = "Attach text or images" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Attach(dialog.FileNames);
    }

    private void DragFiles(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = Composer.IsVisible ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropFiles(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        e.Handled = true;
        if (Composer.IsVisible) Attach(paths);
    }

    private void Paste(object sender, DataObjectPastingEventArgs e)
    {
        try
        {
            if (e.DataObject.GetData(DataFormats.FileDrop) is string[] paths)
            {
                e.CancelCommand();
                Attach(paths);
            }
            else if (e.DataObject.GetData(DataFormats.Bitmap) is BitmapSource image)
            {
                e.CancelCommand();
                AddImage("Clipboard.png", image);
            }
            else if (e.DataObject.GetData(DataFormats.UnicodeText) is string text && text.Length > 4000)
            {
                e.CancelCommand();
                AddFile("Pasted text.txt", "text", Utf8.GetBytes(text));
            }
            else if (e.DataObject.GetDataPresent(DataFormats.UnicodeText))
                e.FormatToApply = DataFormats.UnicodeText;
        }
        catch (Exception ex) { SetStatus(ex.Message); }
    }

    private void Attach(string[] paths)
    {
        foreach (var path in paths)
        {
            try
            {
                if (new FileInfo(path).Length > FileLimit) throw new InvalidDataException("Maximum file size is 5 MB.");
                var bytes = File.ReadAllBytes(path);
                string name = Path.GetFileName(path);
                if (Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tiff")
                    AddImage(name, Decode(bytes));
                else
                {
                    if (Utf8.GetString(bytes).Contains('\0')) throw new InvalidDataException("Expected UTF-8 text or an image.");
                    AddFile(name, "text", bytes);
                }
            }
            catch (Exception ex) { SetStatus($"Could not attach {Path.GetFileName(path)}. {ex.Message}"); }
        }
    }

    private static BitmapSource Decode(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = input;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void AddImage(string name, BitmapSource image)
    {
        if ((long)image.PixelHeight * image.PixelWidth > 16000000) throw new InvalidDataException("Image exceeds 16 megapixels.");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        AddFile(name, "image", stream.ToArray());
    }

    private void AddFile(string name, string kind, byte[] bytes)
    {
        if (readOnly || files.Count >= 12 || bytes.Length > FileLimit || files.Sum(f => f.Size) + bytes.Length > 2 * FileLimit)
            throw new InvalidDataException("Attachments require local storage. Limits are 12 files, 5 MB each, 10 MB total.");
        files.Add(history.Add(name, kind, bytes));
        ShowFiles();
    }

    private void RemoveFile(Attachment file)
    {
        try { history.Remove(file); }
        catch (Exception) { SetStatus("Could not remove local attachment."); }
    }

    private void ShowFiles()
    {
        DraftStrip.Children.Clear();
        foreach (var file in files)
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal };
            var preview = ActionButton(file.Name, () => Preview(file));
            preview.MaxWidth = 210;
            group.Children.Add(preview);
            group.Children.Add(ActionButton("Remove", () =>
            {
                files.Remove(file);
                RemoveFile(file);
                ShowFiles();
            }, PackIconKind.Close));
            DraftStrip.Children.Add(group);
        }
        UpdateControls();
    }

    private void Preview(Attachment file)
    {
        try
        {
            var bytes = history.Read(file);
            var view = new Window
            {
                Owner = Window.GetWindow(this), Width = 600, Height = 470, Title = file.Name,
                Style = (Style)FindResource("EditorWindow"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new ScrollViewer
                {
                    Content = file.Kind == "image" ? new Image { Source = Decode(bytes) } : Selectable(Utf8.GetString(bytes))
                }
            };
            view.ShowDialog();
        }
        catch (Exception) { SetStatus("Could not display this attachment."); }
    }

    private long? pendingId;
    private bool externalReview;
    private long? reviewSession;
    private Func<object>? approved;

    private object ReadAttachment(JObject args)
    {
        var file = current.Index.SelectMany(m => m.Files).Concat(steering?.Files ?? [])
            .FirstOrDefault(f => f.Id.ToString() == (string)args["id"])
            ?? throw new ArgumentException("No such attachment in this conversation.");
        var bytes = history.Read(file);
        return file.Kind == "image" ? new { name = file.Name, imagePng = Convert.ToBase64String(bytes) }
            : new { name = file.Name, text = Utf8.GetString(bytes) };
    }

    private object ReadConversationMessage(JObject args)
    {
        int number = (int?)args["message"] ?? 0;
        int offset = (int?)args["offset"] ?? 0;
        if (number < 1 || number > current.Index.Count || current.Index[number - 1].Id == request.Id)
            throw new ArgumentException("Expected an earlier message number from this conversation.");
        var message = current.ReadRange(history, number - 1, 1)[0];
        string text = message.Text;
        int? step = (int?)args["step"];
        if (step.HasValue)
        {
            if (step < 1 || step > message.Steps.Count) throw new ArgumentException("Invalid tool step number.");
            text = message.Steps[step.Value - 1];
        }
        if (offset < 0 || offset > text.Length || (offset < text.Length && char.IsLowSurrogate(text[offset])))
            throw new ArgumentException("Invalid message offset.");
        int end = offset + Math.Min(4000, text.Length - offset);
        if (end < text.Length && char.IsLowSurrogate(text[end])) end--;
        return new
        {
            message = number, message.Author, message.Time, step, text = text[offset..end],
            nextOffset = end < text.Length ? (int?)end : null,
            files = message.Files.Select(f => new { f.Id, f.Name })
        };
    }

    private void HandleTool(JObject data)
    {
        long id = (long)data["id"];
        string tool = (string)data["name"];
        var args = (JObject)data["arguments"];
        bool external = (bool?)data["external"] == true;
        try
        {
            if (tool == "request_chat_history")
            {
                if (!external) throw new InvalidOperationException("External MCP clients only.");
                RequestHistoryAccess(data, args);
                return;
            }
            if (external && tool is "read_attachment" or "search_conversation" or "read_conversation_message")
                throw new InvalidOperationException("Private conversation data.");
            bool write = tool is "edit_lua" or "paint_sprites" or "edit_object" or "update_appearance" or "recolor_sprites";
            if (external && write)
            {
                if (busy) throw new InvalidOperationException("Wait for the active turn to finish.");
            }
            if (!external && (!busy || stopping)) throw new InvalidOperationException("No active turn.");
            string summary = args.ToString(Formatting.None);
            if (!external) Step($"{tool}  {(summary.Length > 220 ? summary[..220] + "…" : summary)}");
            if (write)
            {
                if (pendingId != null) throw new InvalidOperationException("Await the previous approval first.");
                var proposal = tool switch
                {
                    "paint_sprites" => editor.ChatPaint(args, fileId =>
                    {
                        if (external) throw new ArgumentException("Private attachment.");
                        var file = current.Index.SelectMany(m => m.Files)
                            .FirstOrDefault(f => f.Kind == "image" && f.Id.ToString() == fileId)
                            ?? throw new ArgumentException("Unknown image attachment.");
                        return Decode(history.Read(file));
                    }),
                    "edit_lua" => editor.ChatLuaBatch(args),
                    "edit_object" => editor.ChatEditObject(args),
                    "recolor_sprites" => editor.ChatRecolor(args),
                    _ => editor.ChatProposal(args)
                };
                bool structural = tool == "edit_lua" || tool == "edit_object" &&
                    ((bool?)args["duplicate"] == true || args["frameGroups"] != null);
                if (!external && (ApprovalMode.SelectedIndex == 2 ||
                    (ApprovalMode.SelectedIndex == 1 && !structural)))
                {
                    var applied = proposal.Apply();
                    bridge.Send(new { command = "reply", id, result = applied });
                    Step($"Automatically processed {tool} · {args["category"]}" + (tool == "edit_lua" ? "" : $" #{args["id"]}"));
                    return;
                }
                externalReview = external;
                reviewSession = (long?)data["session"];
                if (external && Preferences.Visibility == Visibility.Visible) ShowPage();
                pendingId = id;
                approved = proposal.Apply;
                ReviewText.Caption = (external ? "External MCP client\n" : "") + proposal.Review;
                Review.Visibility = Visibility.Visible;
                UpdateControls();
                SetStatus("Review the proposed change.");
                return;
            }
            object result = tool switch
            {
                "run_lua" => editor.ChatLua(args),
                "read_attachment" => ReadAttachment(args),
                "search_conversation" => current.Search(history, (string)args["query"],
                    (int?)args["before"] ?? current.Index.Count + 1, (bool?)args["includeSteps"] == true, request),
                "read_conversation_message" => ReadConversationMessage(args),
                _ => editor.ChatRead(tool, args)
            };
            bridge.Send(new { command = "reply", id, result });
        }
        catch (Exception ex)
        {
            string error = ex is ArgumentException or InvalidOperationException ? ex.Message : "Could not read the requested asset.";
            bridge.Send(new { command = "reply", id, error });
            if (!external) Step(error);
        }
    }

    private void ClearReview()
    {
        pendingId = null;
        reviewSession = null;
        externalReview = false;
        approved = null;
        Review.Visibility = Visibility.Collapsed;
        UpdateControls();
    }

    private void RejectClick(object sender, RoutedEventArgs e)
    {
        if (pendingId is not long id) return;
        ClearReview();
        bridge.Send(new { command = "reply", id, error = "User rejected the change. Stop editing." });
        Step("Change rejected");
    }

    private void ApplyClick(object sender, RoutedEventArgs e)
    {
        if (pendingId is not long id || approved == null || (!externalReview && (!busy || stopping))) return;
        var apply = approved;
        ClearReview();
        try
        {
            var result = apply();
            bridge.Send(new { command = "reply", id, result });
            Step("Change applied");
        }
        catch (Exception ex)
        {
            Step(ex.Message);
            bridge.Send(new { command = "reply", id, error = "No change applied. Refresh editor context." });
        }
    }
}
