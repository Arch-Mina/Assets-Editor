using System;
using Google.Protobuf.Collections;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor.Editor.Import
{
    /// <summary>
    /// Outfit / Object / Effect / Missile lanes. Menu index 0..3 matches
    /// <c>DatEditor.ObjectMenu</c>.
    /// </summary>
    public static class AppearanceLanes
    {
        public const int Count = 4;

        public static bool IsValid(int menuIndex) =>
            menuIndex >= 0 && menuIndex < Count;

        public static APPEARANCE_TYPE TypeForMenuIndex(int menuIndex) => menuIndex switch
        {
            0 => APPEARANCE_TYPE.AppearanceOutfit,
            1 => APPEARANCE_TYPE.AppearanceObject,
            2 => APPEARANCE_TYPE.AppearanceEffect,
            3 => APPEARANCE_TYPE.AppearanceMissile,
            _ => throw new ArgumentOutOfRangeException(nameof(menuIndex)),
        };

        public static int MenuIndexForType(APPEARANCE_TYPE type) => type switch
        {
            APPEARANCE_TYPE.AppearanceOutfit => 0,
            APPEARANCE_TYPE.AppearanceObject => 1,
            APPEARANCE_TYPE.AppearanceEffect => 2,
            APPEARANCE_TYPE.AppearanceMissile => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

        public static RepeatedField<Appearance> Lane(Appearances appearances, int menuIndex)
        {
            if (appearances == null) return null;
            return menuIndex switch
            {
                0 => appearances.Outfit,
                1 => appearances.Object,
                2 => appearances.Effect,
                3 => appearances.Missile,
                _ => null,
            };
        }
    }
}
