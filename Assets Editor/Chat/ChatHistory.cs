using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace Assets_Editor;

internal sealed class ChatHistory
{
    internal sealed class Conversation
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Title { get; set; }
        public string Provider { get; set; }
        public string Session { get; set; }
        public string Instructions { get; set; }
        public List<MessageEntry> Index { get; } = [];
        public List<Message> Queue { get; } = [];

        [JsonProperty("Messages")]
        private List<Message> LegacyMessages
        {
            set
            {
                foreach (var message in value) Add(message);
            }
        }

        private readonly Dictionary<Guid, Message> loaded = [];
        private readonly HashSet<Guid> dirty = [];
        internal bool HasChanges => dirty.Count > 0;

        internal void Add(Message message)
        {
            Index.Add(new MessageEntry(message.Id, message.Time, message.Files));
            loaded.Add(message.Id, message);
            dirty.Add(message.Id);
        }

        internal void Changed(Message message)
        {
            if (message != null) dirty.Add(message.Id);
        }

        internal Message[] ReadRange(ChatHistory history, int start, int count)
        {
            var result = new Message[count];
            for (int i = 0; i < count; i++)
            {
                var id = Index[start + i].Id;
                if (!loaded.TryGetValue(id, out var message))
                {
                    message = history.ReadMessage(id);
                    loaded.Add(id, message);
                }
                result[i] = message;
            }
            return result;
        }

        internal object Search(ChatHistory history, string query, int before, bool includeSteps, Message? active)
        {
            if (string.IsNullOrWhiteSpace(query) || query.Length > 256)
                throw new ArgumentException("Expected a search phrase of 1–256 characters.");
            if (before < 1 || before > Index.Count + 1)
                throw new ArgumentException("Invalid message boundary.");

            var matches = new List<object>();
            for (int i = before - 2; i >= 0; i--)
            {
                var id = Index[i].Id;
                if (id == active?.Id) continue;
                var message = loaded.GetValueOrDefault(id) ?? history.ReadMessage(id);
                string text = message.Text;
                int position = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                int? step = null;
                if (position < 0 && includeSteps)
                {
                    for (int j = 0; j < message.Steps.Count; j++)
                    {
                        string line = message.Steps[j];
                        position = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                        if (position < 0) continue;
                        text = line;
                        step = j + 1;
                        break;
                    }
                }
                if (position < 0) continue;
                int start = Math.Max(0, position - 100);
                int end = Math.Min(text.Length, position + query.Length + 100);
                if (start > 0 && char.IsLowSurrogate(text[start])) start--;
                if (end < text.Length && char.IsHighSurrogate(text[end - 1])) end++;
                matches.Add(new { message = i + 1, message.Author, message.Time, step, excerpt = text[start..end] });
                if (matches.Count == 8) return new { matches, nextBefore = i + 1 };
            }
            return new { matches };
        }

        internal void SaveMessages(ChatHistory history)
        {
            foreach (var id in dirty)
                Write(history.MessagePath(id), Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(loaded[id])));
        }

        internal void Saved() => dirty.Clear();

        internal void Release()
        {
            foreach (var id in loaded.Keys.ToArray())
                if (!dirty.Contains(id)) loaded.Remove(id);
        }
    }

    internal sealed record MessageEntry(Guid Id, DateTime Time, List<Attachment> Files);

    internal sealed class Message
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public DateTime Time { get; set; } = DateTime.Now;
        public string Author { get; set; }
        public string Text { get; set; } = "";
        public string Info { get; set; }
        public int Duration { get; set; }
        public List<Attachment> Files { get; set; } = [];
        public List<string> Steps { get; } = [];
    }

    internal record Attachment(Guid Id, string Name, string Kind, int Size);

    public List<Conversation> Conversations { get; } = [];
    public string Provider { get; set; } = "codex";
    public string Instructions { get; set; } = "";
    public Dictionary<string, string> Models { get; } = [];
    public Dictionary<string, string> Efforts { get; } = [];
    public HashSet<string> FastModels { get; } = [];

    private string folder;
    internal string McpDirectory => Path.Combine(folder, "mcp");
    internal string ProjectName { get; private set; }
    private string FileName => Path.Combine(folder, "history.bin");
    private string MessagePath(Guid id) => Path.Combine(folder, "messages", id.ToString("N") + ".bin");

    private Message ReadMessage(Guid id)
    {
        var message = JsonConvert.DeserializeObject<Message>(Encoding.UTF8.GetString(Read(MessagePath(id))));
        if (message == null || message.Id != id) throw new InvalidDataException("Invalid chat message.");
        return message;
    }
    private string FilePath(Attachment file) => Path.Combine(folder, file.Id.ToString("N") + ".bin");

    internal void Load(bool modern)
    {
        string path = modern ? MainWindow._assetsPath : MainWindow._datPath;
        var project = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        ProjectName = Path.GetFileName(project);
        if (modern && ProjectName.Equals("assets", StringComparison.OrdinalIgnoreCase))
            ProjectName = Directory.GetParent(project)?.Name ?? ProjectName;
        string key = (modern ? "assets:" : "dat:") + Path.GetFullPath(path).TrimEnd('\\').ToUpperInvariant();
        folder = Path.Combine(ChatBridge.Root, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))));
        if (!File.Exists(FileName)) return;
        JsonConvert.PopulateObject(Encoding.UTF8.GetString(Read(FileName)), this);
        if (Conversations.Any(chat => chat.HasChanges))
        {
            Save();
            foreach (var chat in Conversations) chat.Release();
        }
    }

    internal static byte[] Read(string path) =>
        ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);

    internal static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        byte[] encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, encrypted);
        File.Move(temporary, path, true);
    }

    internal void Save()
    {
        foreach (var chat in Conversations) chat.SaveMessages(this);
        Write(FileName, Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(this)));
        foreach (var chat in Conversations) chat.Saved();
    }

    internal void RemoveMessages(Conversation chat)
    {
        foreach (var entry in chat.Index) File.Delete(MessagePath(entry.Id));
    }
    internal byte[] Read(Attachment file) => Read(FilePath(file));
    internal void Remove(Attachment file) => File.Delete(FilePath(file));

    internal Attachment Add(string name, string kind, byte[] bytes)
    {
        var file = new Attachment(Guid.NewGuid(), name, kind, bytes.Length);
        Write(FilePath(file), bytes);
        return file;
    }
}
