using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;

namespace Assets_Editor.Editor.Import
{
    /// <summary>
    /// Per-sprite hashes for legacy Compare. Stream bytes are the fast identity
    /// check; pixel hashes run only when two clients encoded the same art differently.
    /// </summary>
    internal sealed class SpriteHashCache
    {
        private readonly Func<int, MemoryStream> _fetch;
        private readonly ConcurrentDictionary<int, HashEntry> _streamHashes = new();
        private readonly ConcurrentDictionary<int, HashEntry> _pixelHashes = new();

        public SpriteHashCache(Func<int, MemoryStream> fetch)
        {
            _fetch = fetch ?? throw new ArgumentNullException(nameof(fetch));
        }

        public byte[] StreamHash(int spriteId) =>
            _streamHashes.GetOrAdd(spriteId, id => new HashEntry(HashStream(id))).Hash;

        public byte[] PixelHash(int spriteId) =>
            _pixelHashes.GetOrAdd(spriteId, id => new HashEntry(HashPixels(id))).Hash;

        private byte[] HashStream(int spriteId)
        {
            using MemoryStream stream = _fetch(spriteId);
            if (stream == null)
                return null;
            if (stream.CanSeek)
                stream.Position = 0;
            return MD5.HashData(stream);
        }

        private byte[] HashPixels(int spriteId)
        {
            using MemoryStream stream = _fetch(spriteId);
            if (stream == null)
                return null;

            if (stream.CanSeek)
                stream.Position = 0;
            using var bitmap = new Bitmap(stream);
            return SpritePixelHasher.HashBitmap(bitmap);
        }

        private sealed class HashEntry
        {
            public HashEntry(byte[] hash) => Hash = hash;
            public byte[] Hash { get; }
        }
    }
}
