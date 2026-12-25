using System.Collections.Generic;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor.Collection
{
    /// <summary>
    /// Drag-drop payload used when the user drags entries out of the
    /// <see cref="AssetsCollectionWindow"/> onto the editor's
    /// <c>ObjListView</c>. The payload carries hashes so the source window can
    /// resolve appearances from its
    /// <see cref="CollectionStore"/> when <c>DoDragDrop</c> returns — we
    /// intentionally don't ship sprite data through the clipboard.
    /// </summary>
    public sealed class CollectionDragPayload
    {
        /// <summary>
        /// SHA-256 hashes (lowercase hex), one per dragged row, in grid order.
        /// </summary>
        public List<string> SourceHashes { get; set; }

        /// <summary>
        /// Menu index (0 = outfit, 1 = object, 2 = effect, 3 = missile) of the
        /// source entries' kind. The drop handler uses this to distinguish a
        /// "kind mismatch" drop (wrong lane) from a genuine "id not found" drop
        /// so it can surface a precise status message.
        /// </summary>
        public int SourceMenuIndex { get; set; }
    }

    /// <summary>
    /// Pending replacement staged by <see cref="DatEditor"/> after a
    /// successful drop and consumed by <see cref="AssetsCollectionWindow"/>
    /// once <c>DoDragDrop</c> returns. The drop handler only captures the
    /// targets — the actual sprite registration + slot swap is done by the
    /// collection window since it owns the <see cref="CollectionStore"/> and
    /// thus the source appearances.
    /// </summary>
    public sealed class PendingCollectionReplace
    {
        /// <summary>Source entry hashes (same order as the drag payload).</summary>
        public List<string> SourceHashes { get; set; }

        /// <summary>
        /// Target appearances to overwrite, aligned with <see cref="SourceHashes"/>.
        /// </summary>
        public List<Appearance> TargetAppearances { get; set; }

        /// <summary>
        /// Which object-menu tab the targets live on (0 = outfit, 1 = object,
        /// 2 = effect, 3 = missile).
        /// </summary>
        public int TargetMenuIndex { get; set; }
    }
}
