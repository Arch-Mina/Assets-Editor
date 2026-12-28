using System;
using System.Collections.Generic;
using System.IO;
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
        public List<Message> Messages { get; } = [];
        public List<Message> Queue { get; } = [];
    }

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
        if (File.Exists(FileName)) JsonConvert.PopulateObject(Encoding.UTF8.GetString(Read(FileName)), this);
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

    internal void Save() => Write(FileName, Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(this)));
    internal byte[] Read(Attachment file) => Read(FilePath(file));
    internal void Remove(Attachment file) => File.Delete(FilePath(file));

    internal Attachment Add(string name, string kind, byte[] bytes)
    {
        var file = new Attachment(Guid.NewGuid(), name, kind, bytes.Length);
        Write(FilePath(file), bytes);
        return file;
    }
}
