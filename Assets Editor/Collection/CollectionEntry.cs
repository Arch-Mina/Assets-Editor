using System;
using System.Collections.Generic;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor.Collection
{
    /// <summary>
    /// In-memory projection of one collection entry. <see cref="Hash"/>,
    /// <see cref="Tags"/>, and <see cref="DateAdded"/> are persisted in
    /// <c>collection.json</c>; <see cref="Kind"/> and <see cref="Appearance"/>
    /// are rebuilt from the matching <c>entries/&lt;hash&gt;.aec</c> file on
    /// load.
    /// </summary>
    public sealed class CollectionEntry
    {
        /// <summary>SHA-256 (lowercase hex, no prefix) of sprite content
        /// (frame groups + embedded sprite bytes + kind). Id/name/flags are
        /// excluded so the same sprites share one entry. Also used as the
        /// <c>entries/&lt;hash&gt;.aec</c> filename.</summary>
        public string Hash { get; set; }

        /// <summary>When this entry was first added to the collection (UTC).</summary>
        public DateTime DateAdded { get; set; }

        /// <summary>Normalized, deduplicated, lowercase tags.</summary>
        public List<string> Tags { get; set; } = new();

        /// <summary>Which lane this entry occupies in the container.</summary>
        public APPEARANCE_TYPE Kind { get; set; }

        /// <summary>The single appearance stored inside <c>entries/&lt;hash&gt;.aec</c>.</summary>
        public Appearance Appearance { get; set; }
    }
}
