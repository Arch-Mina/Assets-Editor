using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Tibia.Protobuf.Appearances;
using Xceed.Wpf.Toolkit;
using TextBox = System.Windows.Controls.TextBox;

namespace Assets_Editor;

public partial class DatEditor
{
    internal sealed record FlagField(Control Control, Func<Appearance, object?> Read, Action<Appearance, object> Write)
    {
        public object? Value => Control switch
        {
            ToggleButton check => check.IsChecked,
            IntegerUpDown number => number.Value,
            ComboBox choice => choice.SelectedIndex,
            TextBox text => text.Text,
            _ => throw new InvalidOperationException()
        };

        public void Show(object? value)
        {
            switch (Control)
            {
                case ToggleButton check:
                    check.IsChecked = (bool?)value;
                    break;
                case IntegerUpDown number:
                    number.Value = (int?)value;
                    break;
                case ComboBox choice:
                    choice.SelectedIndex = (int?)value ?? -1;
                    break;
                case TextBox text:
                    text.Text = (string?)value ?? "";
                    break;
            }
        }
    }

    private RadioButton GetTopOrder(AppearanceFlags flags)
    {
        if (flags.Bank != null) return A_FlagGround;
        if (flags.Clip) return A_FlagClip;
        if (flags.Bottom) return A_FlagBottom;
        if (flags.Top) return A_FlagTop;
        return A_FlagNoTopOrder;
    }

    private void SetTopOrder(AppearanceFlags flags, RadioButton choice)
    {
        flags.Bank = choice == A_FlagGround ? flags.Bank ?? new() : null;
        if (choice == A_FlagClip) flags.Clip = true;
        else flags.ClearClip();
        if (choice == A_FlagBottom) flags.Bottom = true;
        else flags.ClearBottom();
        if (choice == A_FlagTop) flags.Top = true;
        else flags.ClearTop();
    }

    private RadioButton GetWriteMode(AppearanceFlags flags)
    {
        if (flags.WriteOnce != null) return A_FlagWriteOnce;
        if (flags.Write != null) return A_FlagWrite;
        return A_FlagNoWrite;
    }

    private void SetWriteMode(AppearanceFlags flags, RadioButton choice)
    {
        flags.Write = choice == A_FlagWrite ? flags.Write ?? new() : null;
        flags.WriteOnce = choice == A_FlagWriteOnce ? flags.WriteOnce ?? new() : null;
    }

    private List<FlagField>? batchFields;
    private object?[]? batchBaseline;
    private AppearanceFlagNPC[] batchNpcBaseline = [];

    private List<FlagField> CreateBatchFields()
    {
        var fields = new List<FlagField>();
        void Toggle(ToggleButton control, Func<AppearanceFlags, bool> read, Action<AppearanceFlags, bool> write)
        {
            fields.Add(new(control, a => read(a.Flags), (a, value) => write(a.Flags, (bool)value)));
        }

        void Number(Control control, Func<AppearanceFlags, int?> read, Action<AppearanceFlags, int> write)
        {
            fields.Add(new(control, a => read(a.Flags), (a, value) => write(a.Flags, (int)value)));
        }

        void Vocation(CheckBox control, VOCATION value, bool market)
        {
            Toggle(control, f => (market ? f.Market?.RestrictToVocation : f.RestrictToVocation)?.Contains(value) == true,
                (f, enabled) =>
                {
                    var list = market ? f.Market?.RestrictToVocation : f.RestrictToVocation;
                    if (list == null)
                        return;
                    if (enabled && !list.Contains(value))
                        list.Add(value);
                    if (!enabled)
                        list.Remove(value);
                });
        }

        fields.Add(new(A_FlagName, GetFlagName, (a, value) => SetFlagName(a, (string)value)));
        fields.Add(new(A_FlagDescription, a => a.Description, (a, value) => a.Description = (string)value));
        Toggle(A_FlagContainer, f => f.Container, (f, value) =>
        {
            if (value)
            {
                f.Container = true;
                f.ClearLiquidpool();
                f.ClearLiquidcontainer();
            }
            else f.ClearContainer();
        });
        Toggle(A_FlagCumulative, f => f.Cumulative, (f, value) => { if (value) f.Cumulative = true; else f.ClearCumulative(); });
        Toggle(A_FlagUsable, f => f.Usable, (f, value) => { if (value) f.Usable = true; else f.ClearUsable(); });
        Toggle(A_FlagForceuse, f => f.Forceuse, (f, value) => { if (value) f.Forceuse = true; else f.ClearForceuse(); });
        Toggle(A_FlagMultiuse, f => f.Multiuse, (f, value) => { if (value) f.Multiuse = true; else f.ClearMultiuse(); });
        Toggle(A_FlagLiquidpool, f => f.Liquidpool, (f, value) =>
        {
            if (value)
            {
                f.Liquidpool = true;
                f.ClearContainer();
                f.ClearLiquidcontainer();
            }
            else f.ClearLiquidpool();
        });
        Toggle(A_FlagUnpass, f => f.Unpass, (f, value) => { if (value) f.Unpass = true; else f.ClearUnpass(); });
        Toggle(A_FlagUnmove, f => f.Unmove, (f, value) => { if (value) f.Unmove = true; else f.ClearUnmove(); });
        Toggle(A_FlagUnsight, f => f.Unsight, (f, value) => { if (value) f.Unsight = true; else f.ClearUnsight(); });
        Toggle(A_FlagAvoid, f => f.Avoid, (f, value) => { if (value) f.Avoid = true; else f.ClearAvoid(); });
        Toggle(A_FlagNoMoveAnimation, f => f.NoMovementAnimation, (f, value) => { if (value) f.NoMovementAnimation = true; else f.ClearNoMovementAnimation(); });
        Toggle(A_FlagTake, f => f.Take, (f, value) => { if (value) f.Take = true; else f.ClearTake(); });
        Toggle(A_FlagLiquidcontainer, f => f.Liquidcontainer, (f, value) =>
        {
            if (value)
            {
                f.Liquidcontainer = true;
                f.ClearContainer();
                f.ClearLiquidpool();
            }
            else f.ClearLiquidcontainer();
        });
        Toggle(A_FlagHang, f => f.Hang, (f, value) => { if (value) f.Hang = true; else f.ClearHang(); });
        Toggle(A_FlagRotate, f => f.Rotate, (f, value) => { if (value) f.Rotate = true; else f.ClearRotate(); });
        Toggle(A_FlagDontHide, f => f.DontHide, (f, value) => { if (value) f.DontHide = true; else f.ClearDontHide(); });
        Toggle(A_FlagTranslucent, f => f.Translucent, (f, value) => { if (value) f.Translucent = true; else f.ClearTranslucent(); });
        Toggle(A_FlagLyingObject, f => f.LyingObject, (f, value) => { if (value) f.LyingObject = true; else f.ClearLyingObject(); });
        Toggle(A_FlagAnimateAlways, f => f.AnimateAlways, (f, value) => { if (value) f.AnimateAlways = true; else f.ClearAnimateAlways(); });
        Toggle(A_FlagFullGround, f => f.Fullbank, (f, value) => { if (value) f.Fullbank = true; else f.ClearFullbank(); });
        Toggle(A_FlagIgnoreLook, f => f.IgnoreLook, (f, value) => { if (value) f.IgnoreLook = true; else f.ClearIgnoreLook(); });
        Toggle(A_FlagWrap, f => f.Wrap, (f, value) =>
        {
            if (value)
            {
                f.Wrap = true;
                f.ClearUnwrap();
            }
            else f.ClearWrap();
        });
        Toggle(A_FlagUnwrap, f => f.Unwrap, (f, value) =>
        {
            if (value)
            {
                f.Unwrap = true;
                f.ClearWrap();
            }
            else f.ClearUnwrap();
        });
        Toggle(A_FlagTopeffect, f => f.Topeffect, (f, value) => { if (value) f.Topeffect = true; else f.ClearTopeffect(); });
        foreach (var choice in new[] { A_FlagNoTopOrder, A_FlagGround, A_FlagClip, A_FlagBottom, A_FlagTop })
        {
            Toggle(choice, flags => GetTopOrder(flags) == choice, (flags, selected) =>
            {
                if (selected) SetTopOrder(flags, choice);
                else if (GetTopOrder(flags) == choice) SetTopOrder(flags, A_FlagNoTopOrder);
            });
        }
        Number(A_FlagGroundSpeed, f => f.Bank?.HasWaypoints == true ? (int)f.Bank.Waypoints : null,
            (f, value) => { if (f.Bank != null) f.Bank.Waypoints = (uint)value; });
        Toggle(A_FlagNoWrite, f => GetWriteMode(f) == A_FlagNoWrite, (f, value) =>
        {
            if (value) SetWriteMode(f, A_FlagNoWrite);
        });
        Toggle(A_FlagWrite, f => GetWriteMode(f) == A_FlagWrite, (f, value) =>
        {
            if (value) SetWriteMode(f, A_FlagWrite);
            else f.Write = null;
        });
        Number(A_FlagMaxTextLength, f => f.Write?.HasMaxTextLength == true ? (int)f.Write.MaxTextLength : null,
            (f, value) => { if (f.Write != null) f.Write.MaxTextLength = (uint)value; });
        Toggle(A_FlagWriteOnce, f => GetWriteMode(f) == A_FlagWriteOnce, (f, value) =>
        {
            if (value) SetWriteMode(f, A_FlagWriteOnce);
            else f.WriteOnce = null;
        });
        Number(A_FlagMaxTextLengthOnce, f => f.WriteOnce?.HasMaxTextLengthOnce == true ? (int)f.WriteOnce.MaxTextLengthOnce : null,
            (f, value) => { if (f.WriteOnce != null) f.WriteOnce.MaxTextLengthOnce = (uint)value; });
        Toggle(A_FlagLight, f => f.Light != null, (f, value) => f.Light = value ? f.Light ?? new() : null);
        Number(A_FlagLightBrightness, f => f.Light?.HasBrightness == true ? (int)f.Light.Brightness : null,
            (f, value) => { if (f.Light != null) f.Light.Brightness = (uint)value; });
        Number(A_FlagLightColor, f => f.Light?.HasColor == true ? (int)f.Light.Color : null,
            (f, value) => { if (f.Light != null) f.Light.Color = (uint)value; });
        Toggle(A_FlagShift, f => f.Shift != null, (f, value) => f.Shift = value ? f.Shift ?? new() : null);
        Number(A_FlagShiftX, f => f.Shift?.HasX == true ? (int)f.Shift.X : null,
            (f, value) => { if (f.Shift != null) f.Shift.X = (int)value; });
        Number(A_FlagShiftY, f => f.Shift?.HasY == true ? (int)f.Shift.Y : null,
            (f, value) => { if (f.Shift != null) f.Shift.Y = (int)value; });
        Toggle(A_FlagHeight, f => f.Height != null, (f, value) => f.Height = value ? f.Height ?? new() : null);
        Number(A_FlagElevation, f => f.Height?.HasElevation == true ? (int)f.Height.Elevation : null,
            (f, value) => { if (f.Height != null) f.Height.Elevation = (uint)value; });
        Toggle(A_FlagAutomap, f => f.Automap != null, (f, value) => f.Automap = value ? f.Automap ?? new() : null);
        Number(A_FlagAutomapColor, f => f.Automap?.HasColor == true ? (int)f.Automap.Color : null,
            (f, value) => { if (f.Automap != null) f.Automap.Color = (uint)value; });
        Toggle(A_FlagLenshelp, f => f.Lenshelp != null, (f, value) => f.Lenshelp = value ? f.Lenshelp ?? new() : null);
        Number(A_FlagLenshelpId, f => f.Lenshelp?.HasId == true ? (int)f.Lenshelp.Id - 1100 : null,
            (f, value) => { if (f.Lenshelp != null) f.Lenshelp.Id = (uint)(value + 1100); });
        Toggle(A_FlagClothes, f => f.Clothes != null, (f, value) => f.Clothes = value ? f.Clothes ?? new() : null);
        Number(A_FlagClothesSlot, f => f.Clothes?.HasSlot == true ? (int)f.Clothes.Slot : null,
            (f, value) => { if (f.Clothes != null) f.Clothes.Slot = (uint)value; });
        Toggle(A_FlagDefaultAction, f => f.DefaultAction != null, (f, value) => f.DefaultAction = value ? f.DefaultAction ?? new() : null);
        Number(A_FlagDefaultActionType, f => f.DefaultAction?.HasAction == true ? (int)f.DefaultAction.Action : null,
            (f, value) => { if (f.DefaultAction != null) f.DefaultAction.Action = (PLAYER_ACTION)value; });
        Toggle(A_FlagMarket, f => f.Market != null, (f, value) => f.Market = value ? f.Market ?? new() : null);
        Number(A_FlagMarketCategory, f => f.Market?.HasCategory == true ? (int)f.Market.Category - 1 : null,
            (f, value) => { if (f.Market != null) f.Market.Category = (ITEM_CATEGORY)(value + 1); });
        Number(A_FlagMarketTrade, f => f.Market?.HasTradeAsObjectId == true ? (int)f.Market.TradeAsObjectId : null,
            (f, value) => { if (f.Market != null) f.Market.TradeAsObjectId = (uint)value; });
        Number(A_FlagMarketShow, f => f.Market?.HasShowAsObjectId == true ? (int)f.Market.ShowAsObjectId : null,
            (f, value) => { if (f.Market != null) f.Market.ShowAsObjectId = (uint)value; });
        Number(A_FlagMarketlevel, f => f.Market?.HasMinimumLevel == true ? (int)f.Market.MinimumLevel : null,
            (f, value) => { if (f.Market != null) f.Market.MinimumLevel = (uint)value; });

        Toggle(A_FlagWingsOffset, f => f.WingsOffset != null, (f, value) => f.WingsOffset = value ? f.WingsOffset ?? new() : null);
        Number(A_FlagWingsNorthX, f => f.WingsOffset?.HasNorthX == true ? (int)f.WingsOffset.NorthX : null,
            (f, value) => { if (f.WingsOffset != null) f.WingsOffset.NorthX = (int)value; });
        Number(A_FlagWingsNorthY, f => f.WingsOffset?.HasNorthY == true ? (int)f.WingsOffset.NorthY : null,
            (f, value) => { if (f.WingsOffset != null) f.WingsOffset.NorthY = (int)value; });
        Number(A_FlagWingsEastX, f => f.WingsOffset?.HasEastX == true ? (int)f.WingsOffset.EastX : null,
            (f, value) => { if (f.WingsOffset != null) f.WingsOffset.EastX = (int)value; });
        Number(A_FlagWingsEastY, f => f.WingsOffset?.HasEastY == true ? (int)f.WingsOffset.EastY : null,
            (f, value) => { if (f.WingsOffset != null) f.WingsOffset.EastY = (int)value; });
        Number(A_FlagWingsSouthX, f => f.WingsOffset?.HasSouthX == true ? (int)f.WingsOffset.SouthX : null,
            (f, value) => { if (f.WingsOffset != null) f.WingsOffset.SouthX = (int)value; });
        Number(A_FlagWingsSouthY, f => f.WingsOffset?.HasSouthY == true ? (int)f.WingsOffset.SouthY : null,
            (f, value) => { if (f.WingsOffset != null) f.WingsOffset.SouthY = (int)value; });
        Number(A_FlagWingsWestX, f => f.WingsOffset?.HasWestX == true ? (int)f.WingsOffset.WestX : null,
            (f, value) => { if (f.WingsOffset != null) f.WingsOffset.WestX = (int)value; });
        Number(A_FlagWingsWestY, f => f.WingsOffset?.HasWestY == true ? (int)f.WingsOffset.WestY : null,
            (f, value) => { if (f.WingsOffset != null) f.WingsOffset.WestY = (int)value; });

        if (IsLegacy)
        {
            Toggle(A_FlagHookSouth, f => f.HookSouth, (f, value) => { if (value) f.HookSouth = true; else f.ClearHookSouth(); });
            Toggle(A_FlagHookEast, f => f.HookEast, (f, value) => { if (value) f.HookEast = true; else f.ClearHookEast(); });
            Toggle(LegacyShowCharges, f => f.Wearout, (f, value) => { if (value) f.Wearout = true; else f.ClearWearout(); });
            Number(LegacyMarketProfession, f => f.Market?.HasVocation == true ? (int)f.Market.Vocation : null,
                (f, value) => { if (f.Market != null) f.Market.Vocation = (VOCATION)value; });
            Number(A_FlagShiftA, f => f.Shift?.HasA == true ? (int)f.Shift.A : null,
                (f, value) => { if (f.Shift != null) f.Shift.A = (int)value; });
            Number(A_FlagShiftB, f => f.Shift?.HasB == true ? (int)f.Shift.B : null,
                (f, value) => { if (f.Shift != null) f.Shift.B = (int)value; });
            return fields;
        }

        Toggle(A_FlagDecoItemKit, f => f.DecoItemKit, (f, value) => { if (value) f.DecoItemKit = true; else f.ClearDecoItemKit(); });
        Toggle(A_FlagCorpse, f => f.Corpse, (f, value) => { if (value) f.Corpse = true; else f.ClearCorpse(); });
        Toggle(A_FlagPlayerCorpse, f => f.PlayerCorpse, (f, value) => { if (value) f.PlayerCorpse = true; else f.ClearPlayerCorpse(); });
        Toggle(A_FlagAmmo, f => f.Ammo, (f, value) => { if (value) f.Ammo = true; else f.ClearAmmo(); });
        Toggle(A_FlagShowOffSocket, f => f.ShowOffSocket, (f, value) => { if (value) f.ShowOffSocket = true; else f.ClearShowOffSocket(); });
        Toggle(A_FlagReportable, f => f.Reportable, (f, value) => { if (value) f.Reportable = true; else f.ClearReportable(); });
        Toggle(A_FlagReverseAddonEast, f => f.ReverseAddonsEast, (f, value) => { if (value) f.ReverseAddonsEast = true; else f.ClearReverseAddonsEast(); });
        Toggle(A_FlagReverseAddonWest, f => f.ReverseAddonsWest, (f, value) => { if (value) f.ReverseAddonsWest = true; else f.ClearReverseAddonsWest(); });
        Toggle(A_FlagReverseAddonNorth, f => f.ReverseAddonsNorth, (f, value) => { if (value) f.ReverseAddonsNorth = true; else f.ClearReverseAddonsNorth(); });
        Toggle(A_FlagReverseAddonSouth, f => f.ReverseAddonsSouth, (f, value) => { if (value) f.ReverseAddonsSouth = true; else f.ClearReverseAddonsSouth(); });
        Toggle(A_FlagWearOut, f => f.Wearout, (f, value) => { if (value) f.Wearout = true; else f.ClearWearout(); });
        Toggle(A_FlagClockExpire, f => f.Clockexpire, (f, value) => { if (value) f.Clockexpire = true; else f.ClearClockexpire(); });
        Toggle(A_FlagExpire, f => f.Expire, (f, value) => { if (value) f.Expire = true; else f.ClearExpire(); });
        Toggle(A_FlagExpireStop, f => f.Expirestop, (f, value) => { if (value) f.Expirestop = true; else f.ClearExpirestop(); });
        Toggle(A_FlagDualWielding, f => f.DualWielding, (f, value) => { if (value) f.DualWielding = true; else f.ClearDualWielding(); });
        Toggle(A_FlagDeliveryTaskItem, f => f.IsDeliveryTaskItem, (f, value) =>
        {
            if (value) f.IsDeliveryTaskItem = true;
            else f.ClearIsDeliveryTaskItem();
        });
        Toggle(A_FlagImbuementIngredient, f => f.IsImbuementIngredient, (f, value) =>
        {
            if (value) f.IsImbuementIngredient = true;
            else f.ClearIsImbuementIngredient();
        });
        Toggle(A_FlagHook, f => f.Hook != null, (f, value) => f.Hook = value ? f.Hook ?? new() : null);
        Number(A_FlagHookType, f => f.Hook?.HasDirection == true ? (int)f.Hook.Direction - 1 : null,
            (f, value) => { if (f.Hook != null) f.Hook.Direction = (HOOK_TYPE)(value + 1); });
        Toggle(A_FlagChangedToExpire, f => f.Changedtoexpire != null, (f, value) => f.Changedtoexpire = value ? f.Changedtoexpire ?? new() : null);
        Number(A_FlagChangedToExpireId, f => f.Changedtoexpire?.HasFormerObjectTypeid == true ? (int)f.Changedtoexpire.FormerObjectTypeid : null,
            (f, value) => { if (f.Changedtoexpire != null) f.Changedtoexpire.FormerObjectTypeid = (uint)value; });
        Toggle(A_FlagCyclopedia, f => f.Cyclopediaitem != null, (f, value) => f.Cyclopediaitem = value ? f.Cyclopediaitem ?? new() : null);
        Number(A_FlagCyclopediaItem, f => f.Cyclopediaitem?.HasCyclopediaType == true ? (int)f.Cyclopediaitem.CyclopediaType : null,
            (f, value) => { if (f.Cyclopediaitem != null) f.Cyclopediaitem.CyclopediaType = (uint)value; });
        Toggle(A_FlagUpgradeClassification, f => f.Upgradeclassification != null, (f, value) => f.Upgradeclassification = value ? f.Upgradeclassification ?? new() : null);
        Number(A_FlagUpgradeClassificationAmount, f => f.Upgradeclassification?.HasUpgradeClassification == true ? (int)f.Upgradeclassification.UpgradeClassification : null,
            (f, value) => { if (f.Upgradeclassification != null) f.Upgradeclassification.UpgradeClassification = (uint)value; });
        Toggle(A_FlagTopLayerIsBlendLayer, f => f.TopLayerIsBlendLayer, (f, value) =>
        {
            if (value) f.TopLayerIsBlendLayer = true;
            else f.ClearTopLayerIsBlendLayer();
        });
        Toggle(A_FlagExtendedInformation, f => f.ExtendedInformation, (f, value) =>
        {
            if (value) f.ExtendedInformation = true;
            else f.ClearExtendedInformation();
        });
        Toggle(A_FlagTransparency, f => f.Transparencylevel != null, (f, value) => f.Transparencylevel = value ? f.Transparencylevel ?? new() : null);
        Number(A_FlagTransparencyLevel, f => f.Transparencylevel?.HasLevel == true ? (int)f.Transparencylevel.Level : null,
            (f, value) => { if (f.Transparencylevel != null) f.Transparencylevel.Level = (uint)value; });
        Toggle(A_FlagSkillWheelGem, f => f.SkillwheelGem != null, (f, value) => f.SkillwheelGem = value ? f.SkillwheelGem ?? new() : null);
        Number(A_FlagGemQualityId, f => f.SkillwheelGem?.HasGemQualityId == true ? (int)f.SkillwheelGem.GemQualityId : null,
            (f, value) => { if (f.SkillwheelGem != null) f.SkillwheelGem.GemQualityId = (uint)value; });
        Number(A_FlagGemVocationId, f => f.SkillwheelGem?.HasVocationId == true ? (int)f.SkillwheelGem.VocationId : null,
            (f, value) => { if (f.SkillwheelGem != null) f.SkillwheelGem.VocationId = (uint)value; });
        Toggle(A_FlagImbueable, f => f.Imbueable != null, (f, value) => f.Imbueable = value ? f.Imbueable ?? new() : null);
        Number(A_FlagImbueableSlotCount, f => f.Imbueable?.HasSlotCount == true ? (int)f.Imbueable.SlotCount : null,
            (f, value) => { if (f.Imbueable != null) f.Imbueable.SlotCount = (uint)value; });
        Toggle(A_FlagProficiency, f => f.Proficiency != null, (f, value) => f.Proficiency = value ? f.Proficiency ?? new() : null);
        Number(A_FlagProficiencyId, f => f.Proficiency?.HasProficiencyId == true ? (int)f.Proficiency.ProficiencyId : null,
            (f, value) => { if (f.Proficiency != null) f.Proficiency.ProficiencyId = (uint)value; });
        Number(A_FlagMinimumLevel, f => f.HasMinimumLevel ? (int)f.MinimumLevel : null,
            (f, value) => { if (value > 0) f.MinimumLevel = (uint)value; else f.ClearMinimumLevel(); });
        Number(A_FlagWeaponType, f => f.HasWeaponType ? (int)f.WeaponType : null,
            (f, value) => { if (value > 0) f.WeaponType = (WEAPON_TYPE)value; else f.ClearWeaponType(); });
        Vocation(A_FlagProfessionAny, VOCATION.Any, true);
        Vocation(A_FlagRestrictVocAny, VOCATION.Any, false);
        Vocation(A_FlagProfessionNone, VOCATION.None, true);
        Vocation(A_FlagRestrictVocNone, VOCATION.None, false);
        Vocation(A_FlagProfessionKnight, VOCATION.Knight, true);
        Vocation(A_FlagRestrictVocKnight, VOCATION.Knight, false);
        Vocation(A_FlagProfessionPaladin, VOCATION.Paladin, true);
        Vocation(A_FlagRestrictVocPaladin, VOCATION.Paladin, false);
        Vocation(A_FlagProfessionSorcerer, VOCATION.Sorcerer, true);
        Vocation(A_FlagRestrictVocSorcerer, VOCATION.Sorcerer, false);
        Vocation(A_FlagProfessionDruid, VOCATION.Druid, true);
        Vocation(A_FlagRestrictVocDruid, VOCATION.Druid, false);
        Vocation(A_FlagRestrictVocMonk, VOCATION.Monk, false);
        Vocation(A_FlagProfessionPromoted, VOCATION.Promoted, true);
        Vocation(A_FlagRestrictVocPromoted, VOCATION.Promoted, false);
        Toggle(A_FlagNPC, f => f.Npcsaledata.Count > 0, (f, value) => { if (!value) f.Npcsaledata.Clear(); });
        return fields;
    }

    private void LoadBatchFlags()
    {
        batchFields ??= CreateBatchFields();
        var ids = ObjListView.SelectedItems.Cast<ShowList>().Select(row => row.Id).ToHashSet();
        var selected = ObjectGroup.Group.Where(a => ids.Contains(a.Id))
            .Select(a => a.Flags != null ? a : new Appearance { Flags = new(), Name = a.Name, Description = a.Description })
            .ToArray();
        if (selected.Length < 2)
            return;

        foreach (var field in batchFields)
        {
            object? value = null;
            bool first = true;
            foreach (var appearance in selected)
            {
                var current = field.Read(appearance);
                if (field.Control == A_FlagMinimumLevel || field.Control == A_FlagWeaponType)
                    current ??= 0;
                if (!first && !Equals(value, current))
                {
                    value = null;
                    break;
                }
                value = current;
                first = false;
            }
            field.Show(field.Control is RadioButton && value == null ? false : value);
        }

        if (IsModern && selected.Any(a => !a.Flags.Npcsaledata.SequenceEqual(NpcDataList)))
        {
            NpcDataList.Clear();
            A_FlagNPCData.Items.Refresh();
        }
        batchBaseline = batchFields.Select(field => field.Value).ToArray();
        batchNpcBaseline = NpcDataList.Select(npc => npc.Clone()).ToArray();
    }

    private bool SaveBatchFlags()
    {
        if (batchBaseline == null || batchFields == null)
            return false;
        if (IsModern && (!A_FlagNPCData.CommitEdit(DataGridEditingUnit.Cell, true) ||
            !A_FlagNPCData.CommitEdit(DataGridEditingUnit.Row, true)))
            return false;

        var changes = new List<(FlagField Field, object Value)>();
        for (int i = 0; i < batchFields.Count; i++)
        {
            var field = batchFields[i];
            var value = field.Value;
            if (value == null || Equals(value, batchBaseline[i]) || value is int index && index < 0 && field.Control is ComboBox)
                continue;
            changes.Add((field, value));
        }
        bool npcChanged = IsModern && !NpcDataList.SequenceEqual(batchNpcBaseline);
        var ids = ApplyFlagChanges("save selected flags", changes,
            npcChanged && A_FlagNPC.IsChecked != false ? NpcDataList : null);
        StatusBar.ShowMessage($"Saved flags for {ids.Count} objects.");
        return true;
    }

    private HashSet<uint> ApplyFlagChanges(string name, List<(FlagField Field, object Value)> changes,
        IEnumerable<AppearanceFlagNPC>? npcData)
    {
        var ids = ObjListView.SelectedItems.Cast<ShowList>().Select(row => row.Id).ToHashSet();
        var group = ObjectGroup.Group;
        using var edit = BeginProjectEdit(name);
        for (int i = 0; i < group.Count; i++)
        {
            var original = group[i];
            if (!ids.Contains(original.Id))
                continue;
            var updated = original.Clone();
            updated.Flags ??= new AppearanceFlags();
            foreach (var (field, value) in changes)
                field.Write(updated, value);
            if (npcData != null)
            {
                updated.Flags.Npcsaledata.Clear();
                foreach (var npc in npcData)
                    updated.Flags.Npcsaledata.Add(npc.Clone());
            }
            if (original.Flags == null && updated.Flags.Equals(new AppearanceFlags()))
                updated.Flags = null;
            if (updated.Equals(original))
                continue;
            var oldAlpha = original.Flags?.Transparencylevel?.Level ?? 0;
            if (IsModern && oldAlpha != (updated.Flags?.Transparencylevel?.Level ?? 0))
                SetObjectTransparency(updated, (byte)oldAlpha);
            group[i] = updated;
        }
        LoadObjectSelection();
        return ids;
    }
}
