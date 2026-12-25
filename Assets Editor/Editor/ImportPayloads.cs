using System;
using System.Collections.Generic;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor
{
    [Serializable]
    public sealed class ImportObjectDragPayload
    {
        public int CategoryIndex { get; set; }
        public List<int> SourceIndices { get; set; }
    }

    public sealed class PendingImportReplace
    {
        public int SourceCategoryIndex { get; set; }
        public List<int> SourceIndices { get; set; }
        public List<Appearance> TargetAppearances { get; set; }
    }
}
