using Tibia.Protobuf.Appearances;

namespace Assets_Editor.Editor.Import
{
    public enum DiffKind
    {
        New,
        Changed,
        Removed,
        Identical,
    }

    public sealed class AppearanceDiff
    {
        public uint Id { get; init; }
        public int MenuIndex { get; init; }
        public APPEARANCE_TYPE Type { get; init; }
        public DiffKind Kind { get; init; }
        public string Summary { get; init; } = string.Empty;
        public Appearance Import { get; init; }
        public Appearance Main { get; init; }

        public string KindLabel => Kind switch
        {
            DiffKind.New => "New",
            DiffKind.Changed => "Changed",
            DiffKind.Removed => "Removed",
            _ => "Identical",
        };

        public string TypeLabel => MenuIndex switch
        {
            0 => "Outfit",
            1 => "Item",
            2 => "Effect",
            3 => "Missile",
            _ => "?",
        };
    }
}
