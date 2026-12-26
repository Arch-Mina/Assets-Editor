using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Google.Protobuf;
using NAudio.Vorbis;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Assets_Editor.Audio;

internal interface ISoundEntry
{
    uint Id { get; set; }
}

public partial class Clip : ISoundEntry
{
    public string Label => string.IsNullOrEmpty(OriginalFilename) ? Filename : OriginalFilename;
}
public partial class Effect : ISoundEntry { }
public partial class Music : ISoundEntry { }
public partial class Ambience : ISoundEntry { }
public partial class ItemAmbience : ISoundEntry
{
    public Threshold AtCount(uint count) => Thresholds.Where(t => t.Count <= count).MaxBy(t => t.Count);
}

internal sealed class SoundCatalog
{
    public const string CatalogName = "catalog-sound.json";
    public string Folder { get; }
    public SoundBank Bank { get; private set; }
    private readonly JArray catalog;
    private readonly JObject entry;
    private string originalJson;
    private byte[] originalData;
    private readonly Dictionary<string, string> imports = new();

    private readonly List<byte[]> history = [];
    private int revision;
    private byte[] baseline;
    public bool CanUndo => revision > 0;
    public bool CanRedo => revision + 1 < history.Count;
    public bool Dirty => !history[revision].AsSpan().SequenceEqual(baseline);

    public void Record()
    {
        var next = Bank.ToByteArray();
        if (next.AsSpan().SequenceEqual(history[revision]))
            return;
        history.RemoveRange(revision + 1, history.Count - revision - 1);
        history.Add(next);
        if (history.Count > MainWindow.SettingsList.HistoryLimit + 1)
            history.RemoveAt(0);
        revision = history.Count - 1;
    }

    public void Navigate(int delta)
    {
        revision += delta;
        Bank = SoundBank.Parser.ParseFrom(history[revision]);
    }

    public SoundCatalog(string folder)
    {
        Folder = folder;
        originalJson = File.ReadAllText(Path.Combine(folder, CatalogName));
        catalog = JArray.Parse(originalJson);
        entry = catalog.OfType<JObject>().SingleOrDefault(x => (string)x["type"] == "sounds")
            ?? throw new InvalidDataException("No sounds entry in " + CatalogName);
        originalData = File.ReadAllBytes(LocalFile((string)entry["file"]));
        Bank = SoundBank.Parser.ParseFrom(originalData);
        history.Add(Bank.ToByteArray());
        baseline = history[0];
    }

    private string LocalFile(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("Expected a file name inside the sounds folder.");
        return Path.Combine(Folder, name);
    }

    public string Source(string name) => imports.TryGetValue(name, out string path) && !File.Exists(LocalFile(name)) ? path : LocalFile(name);

    private static string ClipName(Stream file) => $"sound-{Convert.ToHexStringLower(SHA256.HashData(file))}.ogg";

    public string Import(string path)
    {
        using var reader = new VorbisWaveReader(path);
        if (reader.Read(new float[4096], 0, 4096) == 0)
            throw new InvalidDataException("This OGG Vorbis clip is empty.");
        using var file = File.OpenRead(path);
        string name = ClipName(file);
        imports[name] = path;
        return name;
    }

    public IList Entries(int index) => index switch
    {
        0 => Bank.Clips, 1 => Bank.Effects, 2 => Bank.Ambiences, 3 => Bank.Groups, 4 => Bank.Tracks,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    // Keep references consistent on rename. Null means check whether deletion is safe.
    public void UpdateReferences(ISoundEntry source, uint? replacement)
    {
        uint Replace() => replacement ?? throw new InvalidOperationException(
            $"ID {source.Id} is still in use. Change its references before deleting it.");
        if (source is Clip)
        {
            foreach (var effect in Bank.Effects)
            {
                if (effect.Single?.ClipId == source.Id)
                    effect.Single.ClipId = Replace();
                if (effect.Random != null)
                    for (int i = 0; i < effect.Random.ClipIds.Count; i++)
                        if (effect.Random.ClipIds[i] == source.Id)
                            effect.Random.ClipIds[i] = Replace();
            }
            foreach (var track in Bank.Tracks.Where(m => m.ClipId == source.Id))
                track.ClipId = Replace();
            foreach (var ambient in Bank.Ambiences.Where(a => a.LoopId == source.Id))
                ambient.LoopId = Replace();
            foreach (var threshold in Bank.Groups.SelectMany(g => g.Thresholds).Where(t => t.LoopId == source.Id))
                threshold.LoopId = Replace();
        }
        if (source is Effect)
            foreach (var layer in Bank.Ambiences.SelectMany(a => a.Layers).Where(l => l.EffectId == source.Id))
                layer.EffectId = Replace();
    }

    public void Save()
    {
        if (!Dirty)
            return;
        string jsonPath = LocalFile(CatalogName);
        if (File.ReadAllText(jsonPath) != originalJson ||
            !File.ReadAllBytes(LocalFile((string)entry["file"])).SequenceEqual(originalData))
            throw new IOException("The sound catalog changed on disk. Reopen the editor before saving.");

        foreach (var file in Bank.Clips.Select(c => c.Filename).Distinct())
        {
            if (!imports.TryGetValue(file, out string source))
                continue;
            if (File.Exists(LocalFile(file)))
            {
                using var existing = File.OpenRead(LocalFile(file));
                if (ClipName(existing) == file)
                    continue;
            }
            using var input = File.OpenRead(source);
            if (ClipName(input) != file)
                throw new IOException("Imported clip has changed. Import it again.");
            input.Position = 0;
            Publish(file, input.CopyTo);
        }
        byte[] data = Bank.ToByteArray();
        if (originalData.SequenceEqual(data))
            return;
        string name = $"sounds-{Convert.ToHexStringLower(SHA256.HashData(data))}.dat";
        Publish(name, stream => stream.Write(data));
        var updated = (JArray)catalog.DeepClone();
        updated[catalog.IndexOf(entry)]["file"] = name;
        Publish(CatalogName, stream =>
        {
            using var writer = new StreamWriter(stream, leaveOpen: true);
            writer.Write(updated.ToString(Formatting.Indented));
        }, true);
        entry["file"] = name;
        originalJson = updated.ToString(Formatting.Indented);
        originalData = data;
        baseline = history[revision];
    }

    private void Publish(string name, Action<Stream> write, bool replace = false)
    {
        string target = LocalFile(name);
        string temp = LocalFile(Guid.NewGuid() + ".tmp");
        try
        {
            using (var stream = File.Create(temp))
                write(stream);
            if (!replace && File.Exists(target))
            {
                using var existing = File.OpenRead(target);
                using var staged = File.OpenRead(temp);
                if (!SHA256.HashData(existing).SequenceEqual(SHA256.HashData(staged)))
                    throw new IOException("A different file already exists at " + target);
                return;
            }
            File.Move(temp, target, replace);
        }
        finally { File.Delete(temp); }
    }
}
