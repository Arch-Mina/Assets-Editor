using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Google.Protobuf;
using Newtonsoft.Json;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor.Collection
{
    /// <summary>
    /// On-disk store for the Assets Collection. Each entry is a self-contained
    /// one-object <c>.aec</c> file (produced by
    /// <c>DatEditor.SerializeCollectionSingle</c>) written as
    /// <c>&lt;root&gt;/entries/&lt;sha256&gt;.aec</c>; a sidecar
    /// <c>&lt;root&gt;/collection.json</c> holds per-entry metadata (tags, date
    /// added).
    ///
    /// <para>
    /// Entries are content-addressable by <b>sprite content</b>: the hash
    /// covers frame-group layout + embedded <c>sprite_data</c> (and kind),
    /// but not <c>Id</c>, name, description, or flags. Two objects with the
    /// same sprites and different flags therefore share one collection entry.
    /// The sidecar stays small (hash, tags, optional date).
    /// </para>
    ///
    /// <para>
    /// Writes are atomic (tmp + replace) to keep the store consistent across
    /// crashes. Multi-instance correctness is achieved by (a) merge-on-save:
    /// the sidecar is re-read right before every write so entries added by
    /// another editor instance are preserved (see
    /// <see cref="SaveSidecar"/>); (b) locally-deleted hashes are tracked so
    /// the merge doesn't resurrect them; and (c) <see cref="Add"/> notices
    /// when a hash already exists on disk (because another instance beat us
    /// to it) and adopts the existing <c>.aec</c> instead of overwriting.
    /// Call <see cref="Reload"/> to pull new entries made by other instances
    /// into memory.
    /// </para>
    /// </summary>
    public sealed class CollectionStore
    {
        private const string SidecarFileName = "collection.json";
        private const string EntriesDirName = "entries";
        private const int CurrentSchemaVersion = 2;

        private readonly string _root;
        private readonly string _entriesDir;
        private readonly string _sidecarPath;

        // hash -> entry, indexed for O(1) dedup/lookup.
        private readonly Dictionary<string, CollectionEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

        // Hashes this instance has removed since the last Load/Reload. Kept so
        // the merge-on-save step doesn't resurrect them when another instance
        // later adds something of its own.
        private readonly HashSet<string> _deletedLocally = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>All entries currently loaded in memory. The enumerable is
        /// a live snapshot — do not mutate it while iterating.</summary>
        public IReadOnlyCollection<CollectionEntry> Entries => _entries.Values;

        /// <summary>Absolute path to the collection root directory.</summary>
        public string Root => _root;

        public CollectionStore(string root)
        {
            if (string.IsNullOrWhiteSpace(root))
                throw new ArgumentException("Collection root must be provided.", nameof(root));

            _root = Path.GetFullPath(root);
            _entriesDir = Path.Combine(_root, EntriesDirName);
            _sidecarPath = Path.Combine(_root, SidecarFileName);
        }

        /// <summary>
        /// Build a store rooted at <c>Settings.json</c> <c>CollectionPath</c>,
        /// resolved relative to the current working directory like
        /// <c>Settings.json</c>. Missing paths fall back to <c>Collection</c>.
        /// </summary>
        public static CollectionStore FromSettings()
        {
            string configured = MainWindow.SettingsList.CollectionPath;
            if (string.IsNullOrWhiteSpace(configured))
            {
                configured = "Collection";
                MainWindow.SettingsList.CollectionPath = configured;
                MainWindow.SaveEditorSettings();
            }

            string resolved = Path.IsPathRooted(configured)
                ? configured
                : Path.GetFullPath(configured);

            return new CollectionStore(resolved);
        }

        /// <summary>
        /// Ensure the on-disk layout exists and hydrate in-memory entries.
        /// Safe to call multiple times; behaves like a full reload.
        /// </summary>
        public void Load()
        {
            _entries.Clear();
            _deletedLocally.Clear();
            Directory.CreateDirectory(_entriesDir);

            // Load sidecar (empty/missing is fine — we treat any untracked
            // entries/ file as an orphan and ignore it rather than auto-tagging).
            var sidecar = ReadSidecar();

            foreach (var record in sidecar.Entries)
            {
                if (string.IsNullOrWhiteSpace(record.Hash))
                    continue;

                string entryPath = Path.Combine(_entriesDir, record.Hash + ".aec");
                if (!File.Exists(entryPath))
                    continue;

                Appearances parsed;
                try
                {
                    using var fs = File.OpenRead(entryPath);
                    parsed = Appearances.Parser.ParseFrom(fs);
                }
                catch
                {
                    continue;
                }

                if (!TryExtractSingle(parsed, out var appearance, out var kind))
                    continue;

                _entries[record.Hash] = new CollectionEntry
                {
                    Hash = record.Hash,
                    DateAdded = ResolveDateAdded(record.AddedAt, entryPath),
                    Tags = NormalizeTags(record.Tags),
                    Kind = kind,
                    Appearance = appearance,
                };
            }

            // Older collections hashed the full .aec (including flags/id).
            // Re-key onto sprite-content hashes so duplicates match going forward.
            MigrateToSpriteContentHashes();
        }

        /// <summary>
        /// Add a serialized-single <see cref="Appearances"/> package to the
        /// store. Returns the resulting entry — new or existing — together
        /// with a flag indicating whether it was a duplicate.
        ///
        /// <para>
        /// Content-addressable dedup runs in three layers: (1) in-memory for
        /// the current instance; (2) on-disk <c>.aec</c> file presence — if
        /// another editor instance already wrote the same entry, we pick it
        /// up instead of overwriting; (3) sidecar merge on save, see
        /// <see cref="SaveSidecar"/>.
        /// </para>
        /// </summary>
        /// <param name="package">
        /// Must contain exactly one <see cref="Appearance"/> across its four
        /// lanes (i.e. output from <c>DatEditor.SerializeCollectionSingle</c>).
        /// </param>
        /// <param name="tags">Tags to attach if the entry is new. May be null.</param>
        public AddResult Add(Appearances package, IEnumerable<string> tags)
        {
            if (package == null) throw new ArgumentNullException(nameof(package));

            if (!TryExtractSingle(package, out var appearance, out var kind))
                throw new ArgumentException(
                    "Expected a package with exactly one appearance.", nameof(package));

            byte[] bytes = package.ToByteArray();
            // Dedup key is sprite content only — flags/id/name do not matter.
            string hash = ComputeSpriteContentHash(appearance, kind);
            var normalized = NormalizeTags(tags);

            if (_entries.TryGetValue(hash, out var existing))
            {
                return new AddResult
                {
                    Entry = existing,
                    AlreadyExisted = true,
                };
            }

            // Another instance may have added this entry while our in-memory
            // view was stale. Detect it by the on-disk file, adopt it, and
            // rehydrate it into our map so the next Save keeps it.
            Directory.CreateDirectory(_entriesDir);
            string entryPath = Path.Combine(_entriesDir, hash + ".aec");
            if (File.Exists(entryPath))
            {
                if (TryLoadEntryFromDisk(hash, out var adopted))
                {
                    _entries[hash] = adopted;
                    _deletedLocally.Remove(hash);
                    return new AddResult { Entry = adopted, AlreadyExisted = true };
                }
                // If the file exists but is unreadable, fall through and
                // rewrite it — we own the canonical bytes here.
            }

            // Atomic: write the .aec first (its hash is its filename — if the
            // final rename never happens we just leave an orphan entry that
            // the next Load() will ignore since the sidecar doesn't reference it).
            WriteAllBytesAtomic(entryPath, bytes);

            var entry = new CollectionEntry
            {
                Hash = hash,
                DateAdded = DateTime.UtcNow,
                Tags = normalized,
                Kind = kind,
                Appearance = appearance,
            };
            _entries[hash] = entry;
            _deletedLocally.Remove(hash);

            SaveSidecar();

            return new AddResult
            {
                Entry = entry,
                AlreadyExisted = false,
            };
        }

        /// <summary>Remove the entry with the given hash. No-op if it doesn't exist.</summary>
        public bool Remove(string hash)
        {
            if (string.IsNullOrWhiteSpace(hash)) return false;
            if (!_entries.Remove(hash)) return false;

            string entryPath = Path.Combine(_entriesDir, hash + ".aec");
            try { File.Delete(entryPath); } catch { /* best-effort */ }

            // Remember the deletion so the next merged save doesn't pick the
            // hash back up from another instance's stale sidecar state.
            _deletedLocally.Add(hash);

            SaveSidecar();
            return true;
        }

        /// <summary>
        /// Remove several entries in one sidecar write. Duplicate hashes are
        /// ignored after the first successful removal.
        /// </summary>
        public int RemoveEntries(IEnumerable<string> hashes)
        {
            if (hashes == null) return 0;

            int n = 0;
            foreach (var hash in hashes.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(hash)) continue;
                if (!_entries.Remove(hash)) continue;

                string entryPath = Path.Combine(_entriesDir, hash + ".aec");
                try { File.Delete(entryPath); } catch { /* best-effort */ }
                _deletedLocally.Add(hash);
                n++;
            }

            if (n > 0) SaveSidecar();
            return n;
        }

        /// <summary>
        /// Assign the same normalized tag list to every known hash in the set.
        /// One sidecar write when at least one entry is updated.
        /// </summary>
        public int ReplaceTagsForAll(IEnumerable<string> hashes, IEnumerable<string> tags)
        {
            if (hashes == null) return 0;

            var normalized = NormalizeTags(tags);
            int n = 0;
            foreach (var hash in hashes.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(hash)) continue;
                if (!_entries.TryGetValue(hash, out var entry)) continue;
                entry.Tags = new List<string>(normalized);
                n++;
            }

            if (n > 0) SaveSidecar();
            return n;
        }

        /// <summary>
        /// Union of every tag currently present on loaded entries, sorted
        /// case-insensitively. Used by the Add dialog and any UI that needs
        /// the live collection vocabulary (not Settings.json).
        /// </summary>
        public IReadOnlyList<string> GetAllTags()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in _entries.Values)
                foreach (var tag in entry.Tags)
                    if (!string.IsNullOrWhiteSpace(tag))
                        set.Add(tag);

            return set.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Reload from disk: discards the in-memory view (including the
        /// locally-deleted set) and re-hydrates from <c>collection.json</c>
        /// plus the <c>.aec</c> files on disk. Use this to pick up changes
        /// made by other editor instances sharing the same collection root.
        /// </summary>
        public void Reload() => Load();

        // --- internals ---------------------------------------------------------

        private static bool TryExtractSingle(Appearances package, out Appearance appearance, out APPEARANCE_TYPE kind)
        {
            int total = package.Outfit.Count + package.Object.Count + package.Effect.Count + package.Missile.Count;
            if (total != 1)
            {
                appearance = null;
                kind = default;
                return false;
            }

            if (package.Outfit.Count == 1) { appearance = package.Outfit[0]; kind = APPEARANCE_TYPE.AppearanceOutfit; return true; }
            if (package.Object.Count == 1) { appearance = package.Object[0]; kind = APPEARANCE_TYPE.AppearanceObject; return true; }
            if (package.Effect.Count == 1) { appearance = package.Effect[0]; kind = APPEARANCE_TYPE.AppearanceEffect; return true; }
            appearance = package.Missile[0]; kind = APPEARANCE_TYPE.AppearanceMissile; return true;
        }

        private static string ComputeHash(byte[] bytes)
        {
            Span<byte> digest = stackalloc byte[32];
            SHA256.HashData(bytes, digest);
            // Lowercase hex — short enough to embed in filenames on every platform.
            return Convert.ToHexString(digest).ToLowerInvariant();
        }

        /// <summary>
        /// SHA-256 of kind + appearance with id/name/description/flags stripped.
        /// Frame groups and <c>sprite_data</c> remain, so identical sprites
        /// collide even when gameplay flags differ.
        /// </summary>
        private static string ComputeSpriteContentHash(Appearance appearance, APPEARANCE_TYPE kind)
        {
            if (appearance == null)
                throw new ArgumentNullException(nameof(appearance));

            var canonical = appearance.Clone();
            canonical.ClearId();
            canonical.ClearName();
            canonical.ClearDescription();
            canonical.ClearAppearanceType();
            canonical.Flags = null;

            // Kind is taken from the package lane (not Appearance.AppearanceType),
            // so the same sprite tiles in Outfit vs Object stay distinct.
            Span<byte> kindPrefix = stackalloc byte[4];
            BitConverter.TryWriteBytes(kindPrefix, (int)kind);

            int payloadLen = canonical.CalculateSize();
            byte[] payload = new byte[4 + payloadLen];
            kindPrefix.CopyTo(payload);
            canonical.WriteTo(payload.AsSpan(4));
            return ComputeHash(payload);
        }

        /// <summary>
        /// Re-key in-memory entries (and on-disk <c>.aec</c> filenames) from any
        /// legacy full-package hash onto <see cref="ComputeSpriteContentHash"/>.
        /// Collisions under the new scheme keep the older entry and union tags.
        /// </summary>
        private void MigrateToSpriteContentHashes()
        {
            if (_entries.Count == 0) return;

            bool changed = false;
            var byNewHash = new Dictionary<string, CollectionEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in _entries.Values
                         .OrderBy(e => e.DateAdded)
                         .ThenBy(e => e.Hash, StringComparer.OrdinalIgnoreCase)
                         .ToList())
            {
                string newHash = ComputeSpriteContentHash(entry.Appearance, entry.Kind);
                if (string.Equals(entry.Hash, newHash, StringComparison.OrdinalIgnoreCase))
                {
                    if (!byNewHash.ContainsKey(newHash))
                        byNewHash[newHash] = entry;
                    continue;
                }

                changed = true;
                string oldHash = entry.Hash;
                string oldPath = Path.Combine(_entriesDir, oldHash + ".aec");
                string newPath = Path.Combine(_entriesDir, newHash + ".aec");

                if (byNewHash.TryGetValue(newHash, out var kept))
                {
                    // Same sprites already represented — keep earlier entry, merge tags.
                    var merged = NormalizeTags(kept.Tags.Concat(entry.Tags ?? Enumerable.Empty<string>()));
                    kept.Tags = merged;
                    _deletedLocally.Add(oldHash);
                    try { if (File.Exists(oldPath)) File.Delete(oldPath); } catch { /* best-effort */ }
                    continue;
                }

                try
                {
                    if (File.Exists(oldPath))
                    {
                        if (!File.Exists(newPath))
                            File.Move(oldPath, newPath);
                        else
                            File.Delete(oldPath);
                    }
                }
                catch
                {
                    // If rename fails, still re-key in memory; next Add may rewrite.
                }

                _deletedLocally.Add(oldHash);
                entry.Hash = newHash;
                byNewHash[newHash] = entry;
            }

            if (!changed && byNewHash.Count == _entries.Count) return;

            _entries.Clear();
            foreach (var kv in byNewHash)
                _entries[kv.Key] = kv.Value;

            SaveSidecar();
        }

        private static List<string> NormalizeTags(IEnumerable<string> tags)
        {
            if (tags == null) return new List<string>();
            return tags
                .Select(NormalizeTag)
                .Where(t => !string.IsNullOrEmpty(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string NormalizeTag(string tag)
            => tag == null ? string.Empty : tag.Trim().ToLowerInvariant();

        private static DateTime ResolveDateAdded(DateTime? addedAt, string aecFilePath)
        {
            if (addedAt.HasValue)
                return NormalizeIncomingUtc(addedAt.Value);
            if (!string.IsNullOrEmpty(aecFilePath) && File.Exists(aecFilePath))
                return File.GetLastWriteTimeUtc(aecFilePath);
            return DateTime.UtcNow;
        }

        private static DateTime NormalizeIncomingUtc(DateTime dt)
        {
            return dt.Kind switch
            {
                DateTimeKind.Utc => dt,
                DateTimeKind.Local => dt.ToUniversalTime(),
                _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc),
            };
        }

        private static DateTime NormalizeUtcForSerialize(DateTime dt)
        {
            if (dt == default)
                return DateTime.UtcNow;
            return NormalizeIncomingUtc(dt);
        }

        private static void WriteAllBytesAtomic(string finalPath, byte[] bytes)
        {
            string tmpPath = finalPath + ".tmp";
            File.WriteAllBytes(tmpPath, bytes);
            // File.Replace requires the destination to exist on some platforms,
            // so prefer Move with overwrite semantics.
            if (File.Exists(finalPath)) File.Delete(finalPath);
            File.Move(tmpPath, finalPath);
        }

        /// <summary>
        /// Merge-aware sidecar write. Reads the current on-disk sidecar,
        /// applies our local modifications (adds/tag edits win; locally
        /// deleted hashes are removed; anything else on disk is preserved so
        /// concurrent adds from another editor instance survive), then
        /// atomically swaps the sidecar file.
        ///
        /// <para>
        /// There is still a narrow read-modify-write race window between
        /// two instances saving at the same millisecond — for a desktop tool
        /// with a handful of instances this is acceptable; entries aren't
        /// lost, at most a tag-edit from one side might be briefly
        /// overwritten until the next save.
        /// </para>
        /// </summary>
        private void SaveSidecar()
        {
            var onDisk = ReadSidecar();
            var merged = new Dictionary<string, SidecarEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (var rec in onDisk.Entries)
            {
                if (string.IsNullOrWhiteSpace(rec.Hash)) continue;
                if (_deletedLocally.Contains(rec.Hash)) continue;
                merged[rec.Hash] = rec;
            }

            foreach (var entry in _entries.Values)
            {
                merged[entry.Hash] = new SidecarEntry
                {
                    Hash = entry.Hash,
                    AddedAt = NormalizeUtcForSerialize(entry.DateAdded),
                    Tags = entry.Tags,
                };
            }

            var sidecar = new SidecarFile
            {
                SchemaVersion = CurrentSchemaVersion,
                Entries = merged.Values
                    .OrderBy(e => e.AddedAt ?? DateTime.MaxValue)
                    .ThenBy(e => e.Hash, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
            };

            string json = JsonConvert.SerializeObject(sidecar, Formatting.Indented);
            Directory.CreateDirectory(_root);

            string tmpPath = _sidecarPath + ".tmp";
            File.WriteAllText(tmpPath, json);
            if (File.Exists(_sidecarPath)) File.Delete(_sidecarPath);
            File.Move(tmpPath, _sidecarPath);
        }

        /// <summary>
        /// Try to parse <c>entries/&lt;hash&gt;.aec</c> back into a
        /// <see cref="CollectionEntry"/>. Tags are pulled from the on-disk
        /// sidecar so we stay consistent with other instances' edits. Used
        /// when <see cref="Add"/> discovers an entry that another instance
        /// wrote while we weren't looking.
        /// </summary>
        private bool TryLoadEntryFromDisk(string hash, out CollectionEntry entry)
        {
            entry = null;
            string entryPath = Path.Combine(_entriesDir, hash + ".aec");
            if (!File.Exists(entryPath)) return false;

            Appearances parsed;
            try
            {
                using var fs = File.OpenRead(entryPath);
                parsed = Appearances.Parser.ParseFrom(fs);
            }
            catch
            {
                return false;
            }

            if (!TryExtractSingle(parsed, out var appearance, out var kind))
                return false;

            // Carry over the other instance's tag list and date when we can read it.
            List<string> tags = new();
            DateTime? addedAt = null;
            try
            {
                var sidecar = ReadSidecar();
                var rec = sidecar.Entries?.FirstOrDefault(e =>
                    string.Equals(e.Hash, hash, StringComparison.OrdinalIgnoreCase));
                if (rec?.Tags != null) tags = NormalizeTags(rec.Tags);
                addedAt = rec?.AddedAt;
            }
            catch
            {
                // Sidecar read failure is non-fatal; the entry still comes
                // back with an empty tag list.
            }

            entry = new CollectionEntry
            {
                Hash = hash,
                DateAdded = ResolveDateAdded(addedAt, entryPath),
                Tags = tags,
                Kind = kind,
                Appearance = appearance,
            };
            return true;
        }

        private SidecarFile ReadSidecar()
        {
            if (!File.Exists(_sidecarPath))
                return new SidecarFile { SchemaVersion = CurrentSchemaVersion, Entries = new List<SidecarEntry>() };

            try
            {
                string json = File.ReadAllText(_sidecarPath);
                var parsed = JsonConvert.DeserializeObject<SidecarFile>(json);
                if (parsed == null)
                    return new SidecarFile { SchemaVersion = CurrentSchemaVersion, Entries = new List<SidecarEntry>() };

                parsed.Entries ??= new List<SidecarEntry>();
                return parsed;
            }
            catch
            {
                // A corrupt sidecar is treated as "start fresh" — the on-disk
                // .aec files are still intact and will be picked up as new
                // entries if the user chooses to re-add them.
                return new SidecarFile { SchemaVersion = CurrentSchemaVersion, Entries = new List<SidecarEntry>() };
            }
        }

        // --- nested DTOs -------------------------------------------------------

        public sealed class AddResult
        {
            public CollectionEntry Entry { get; init; }
            public bool AlreadyExisted { get; init; }
        }

        private sealed class SidecarFile
        {
            public int SchemaVersion { get; set; }
            public List<SidecarEntry> Entries { get; set; }
        }

        private sealed class SidecarEntry
        {
            public string Hash { get; set; }

            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public DateTime? AddedAt { get; set; }

            public List<string> Tags { get; set; }
        }
    }
}
