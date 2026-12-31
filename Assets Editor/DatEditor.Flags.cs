using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tibia.Protobuf.Appearances;
using System.Windows.Media;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        List<AppearanceFlagNPC> NpcDataList = [];
        private void LoadCurrentObjectAppearances()
        {
            var flags = CurrentObjectAppearance.Flags;

            if (flags == null)
            {
                flags = CurrentObjectAppearance.Flags = new();
                MainWindow.Log("Missing flags for appearance id " + CurrentObjectAppearance.Id);
            }
            int count = ObjListView.SelectedItems.Count;
            FillObjectIds.IsEnabled = count <= 1;
            Tab1.Header = count > 1 ? $"AppearanceFlags (bulk edit: {count} objects selected)" : $"AppearanceFlags (id: {CurrentObjectAppearance.Id})";
            GetTopOrder(flags).IsChecked = true;
            A_FlagGroundSpeed.Value = (int)(flags.Bank?.Waypoints ?? 0);
            A_FlagContainer.IsChecked = flags.Container;
            A_FlagCumulative.IsChecked = flags.Cumulative;
            A_FlagUsable.IsChecked = flags.Usable;
            A_FlagForceuse.IsChecked = flags.Forceuse;
            A_FlagMultiuse.IsChecked = flags.Multiuse;
            GetWriteMode(flags).IsChecked = true;
            A_FlagMaxTextLength.Value = (flags.Write != null && flags.Write.HasMaxTextLength) ? (int)flags.Write.MaxTextLength : 0;
            A_FlagMaxTextLengthOnce.Value = (flags.WriteOnce != null && flags.WriteOnce.HasMaxTextLengthOnce) ? (int)flags.WriteOnce.MaxTextLengthOnce : 0;
            A_FlagLiquidpool.IsChecked = flags.Liquidpool;
            A_FlagUnpass.IsChecked = flags.Unpass;
            A_FlagUnmove.IsChecked = flags.Unmove;
            A_FlagUnsight.IsChecked = flags.Unsight;
            A_FlagAvoid.IsChecked = flags.Avoid;
            A_FlagNoMoveAnimation.IsChecked = flags.NoMovementAnimation;
            A_FlagTake.IsChecked = flags.Take;
            A_FlagLiquidcontainer.IsChecked = flags.Liquidcontainer;
            A_FlagHang.IsChecked = flags.Hang;
            A_FlagRotate.IsChecked = flags.Rotate;
            A_FlagLight.IsChecked = flags.Light != null;
            A_FlagLightBrightness.Value = (flags.Light != null && flags.Light.HasBrightness) ? (int)flags.Light.Brightness : 0;
            A_FlagLightColor.Value = (flags.Light != null && flags.Light.HasColor) ? (int)flags.Light.Color : 0;
            A_FlagDontHide.IsChecked = flags.DontHide;
            A_FlagTranslucent.IsChecked = flags.Translucent;
            A_FlagShift.IsChecked = flags.Shift != null;
            A_FlagShiftX.Value = (flags.Shift != null && flags.Shift.HasX) ? (int)flags.Shift.X : 0;
            A_FlagShiftY.Value = (flags.Shift != null && flags.Shift.HasY) ? (int)flags.Shift.Y : 0;
            A_FlagHeight.IsChecked = flags.Height != null;
            A_FlagElevation.Value = (flags.Height != null && flags.Height.HasElevation) ? (int)flags.Height.Elevation : 0;
            A_FlagLyingObject.IsChecked = flags.LyingObject;
            A_FlagAnimateAlways.IsChecked = flags.AnimateAlways;
            A_FlagAutomap.IsChecked = flags.Automap != null;
            A_FlagAutomapColor.Value = (flags.Automap != null && flags.Automap.HasColor) ? (int)flags.Automap.Color : 0;

            // safely assign lenshelp value
            A_FlagLenshelp.IsChecked = flags.Lenshelp != null;
            Utils.SafeGetLensHelp(A_FlagLenshelpId, flags.Lenshelp);

            A_FlagFullGround.IsChecked = flags.Fullbank;
            A_FlagIgnoreLook.IsChecked = flags.IgnoreLook;
            A_FlagClothes.IsChecked = (flags.Clothes != null && flags.Clothes.HasSlot) ? true : false;
            A_FlagClothesSlot.SelectedIndex = (flags.Clothes != null && flags.Clothes.HasSlot) ? (int)flags.Clothes.Slot : -1;
            A_FlagDefaultAction.IsChecked = flags.DefaultAction != null;
            A_FlagDefaultActionType.SelectedIndex = (flags.DefaultAction != null && flags.DefaultAction.HasAction) ? (int)flags.DefaultAction.Action : -1;
            A_FlagMarket.IsChecked = flags.Market != null;
            A_FlagMarketCategory.SelectedIndex = (flags.Market != null && flags.Market.HasCategory) ? (int)flags.Market.Category - 1 : -1;
            A_FlagMarketTrade.Value = (flags.Market != null && flags.Market.HasTradeAsObjectId) ? (int)flags.Market.TradeAsObjectId : 0;
            A_FlagMarketShow.Value = (flags.Market != null && flags.Market.HasShowAsObjectId) ? (int)flags.Market.ShowAsObjectId : 0;
            A_FlagMarketlevel.Value = (flags.Market != null && flags.Market.HasMinimumLevel) ? (int)flags.Market.MinimumLevel : 0;
            A_FlagName.Text = GetFlagName(CurrentObjectAppearance);
            A_FlagDescription.Text = CurrentObjectAppearance.HasDescription ? CurrentObjectAppearance.Description : null;
            A_FlagWrap.IsChecked = flags.Wrap;
            A_FlagUnwrap.IsChecked = flags.Unwrap;
            A_FlagTopeffect.IsChecked = flags.Topeffect;
            A_FullInfo.Text = loadedAppearance.FrameGroup.Count == 0
                ? loadedAppearance.ToString() : CurrentObjectAppearance.ToString();
            A_FlagWingsOffset.IsChecked = flags.WingsOffset != null;
            A_FlagWingsNorthX.Value = (flags.WingsOffset != null && flags.WingsOffset.HasNorthX) ? (int)flags.WingsOffset.NorthX : 0;
            A_FlagWingsNorthY.Value = (flags.WingsOffset != null && flags.WingsOffset.HasNorthY) ? (int)flags.WingsOffset.NorthY : 0;
            A_FlagWingsEastX.Value = (flags.WingsOffset != null && flags.WingsOffset.HasEastX) ? (int)flags.WingsOffset.EastX : 0;
            A_FlagWingsEastY.Value = (flags.WingsOffset != null && flags.WingsOffset.HasEastY) ? (int)flags.WingsOffset.EastY : 0;
            A_FlagWingsSouthX.Value = (flags.WingsOffset != null && flags.WingsOffset.HasSouthX) ? (int)flags.WingsOffset.SouthX : 0;
            A_FlagWingsSouthY.Value = (flags.WingsOffset != null && flags.WingsOffset.HasSouthY) ? (int)flags.WingsOffset.SouthY : 0;
            A_FlagWingsWestX.Value = (flags.WingsOffset != null && flags.WingsOffset.HasWestX) ? (int)flags.WingsOffset.WestX : 0;
            A_FlagWingsWestY.Value = (flags.WingsOffset != null && flags.WingsOffset.HasWestY) ? (int)flags.WingsOffset.WestY : 0;
            if (IsLegacy)
                LoadLegacyFlags(flags);
            else
                LoadModernFlags(flags);
        }

        private void LoadLegacyFlags(AppearanceFlags flags)
        {
            A_FlagHookSouth.IsChecked = flags.HookSouth;
            A_FlagHookEast.IsChecked = flags.HookEast;
            A_FlagShiftA.Value = (flags.Shift != null && flags.Shift.HasA) ? (int)flags.Shift.A : 0;
            A_FlagShiftB.Value = (flags.Shift != null && flags.Shift.HasB) ? (int)flags.Shift.B : 0;
            LegacyShowCharges.IsChecked = flags.Wearout;
            LegacyMarketProfession.SelectedIndex = flags.Market?.HasVocation == true ? (int)flags.Market.Vocation : 0;
        }

        private void LoadModernFlags(AppearanceFlags flags)
        {
            A_FlagHook.IsChecked = flags.Hook != null;
            A_FlagHookType.SelectedIndex = (flags.Hook != null && flags.Hook.HasDirection) ? (int)flags.Hook.Direction - 1 : -1;
            A_FlagProfessionAny.IsChecked = false;
            A_FlagProfessionNone.IsChecked = false;
            A_FlagProfessionKnight.IsChecked = false;
            A_FlagProfessionPaladin.IsChecked = false;
            A_FlagProfessionSorcerer.IsChecked = false;
            A_FlagProfessionDruid.IsChecked = false;
            A_FlagProfessionPromoted.IsChecked = false;
            if (flags.Market != null && flags.Market.RestrictToVocation.Count > 0)
            {
                foreach (var profession in flags.Market.RestrictToVocation)
                {
                    if (profession == VOCATION.Any)
                        A_FlagProfessionAny.IsChecked = true;
                    else if (profession == VOCATION.None)
                        A_FlagProfessionNone.IsChecked = true;
                    else if (profession == VOCATION.Knight)
                        A_FlagProfessionKnight.IsChecked = true;
                    else if (profession == VOCATION.Paladin)
                        A_FlagProfessionPaladin.IsChecked = true;
                    else if (profession == VOCATION.Sorcerer)
                        A_FlagProfessionSorcerer.IsChecked = true;
                    else if (profession == VOCATION.Druid)
                        A_FlagProfessionDruid.IsChecked = true;
                    else if (profession == VOCATION.Promoted)
                        A_FlagProfessionPromoted.IsChecked = true;
                }
            }
            A_FlagDecoItemKit.IsChecked = flags.DecoItemKit;
            A_FlagChangedToExpire.IsChecked = flags.Changedtoexpire != null;
            A_FlagChangedToExpireId.Value = (flags.Changedtoexpire != null && flags.Changedtoexpire.HasFormerObjectTypeid) ? (int)flags.Changedtoexpire.FormerObjectTypeid : 0;
            A_FlagCorpse.IsChecked = flags.Corpse;
            A_FlagPlayerCorpse.IsChecked = flags.PlayerCorpse;
            A_FlagCyclopedia.IsChecked = flags.Cyclopediaitem != null;
            A_FlagCyclopediaItem.Value = (flags.Cyclopediaitem != null && flags.Cyclopediaitem.HasCyclopediaType) ? (int)flags.Cyclopediaitem.CyclopediaType : 0;
            A_FlagAmmo.IsChecked = flags.Ammo;
            A_FlagShowOffSocket.IsChecked = flags.ShowOffSocket;
            A_FlagReportable.IsChecked = flags.Reportable;
            A_FlagReverseAddonEast.IsChecked = flags.ReverseAddonsEast;
            A_FlagReverseAddonWest.IsChecked = flags.ReverseAddonsWest;
            A_FlagReverseAddonNorth.IsChecked = flags.ReverseAddonsNorth;
            A_FlagReverseAddonSouth.IsChecked = flags.ReverseAddonsSouth;
            A_FlagWearOut.IsChecked = flags.Wearout;
            A_FlagClockExpire.IsChecked = flags.Clockexpire;
            A_FlagExpire.IsChecked = flags.Expire;
            A_FlagExpireStop.IsChecked = flags.Expirestop;
            A_FlagUpgradeClassification.IsChecked = flags.Upgradeclassification != null;
            A_FlagUpgradeClassificationAmount.Value = (flags.Upgradeclassification != null && flags.Upgradeclassification.HasUpgradeClassification) ? (int)flags.Upgradeclassification.UpgradeClassification : 0;

            A_FlagSkillWheelGem.IsChecked = flags.SkillwheelGem != null;
            A_FlagGemQualityId.Value = (flags.SkillwheelGem != null && flags.SkillwheelGem.HasGemQualityId) ? (int)flags.SkillwheelGem.GemQualityId : 0;
            A_FlagGemVocationId.Value = (flags.SkillwheelGem != null && flags.SkillwheelGem.HasVocationId) ? (int)flags.SkillwheelGem.VocationId : 0;

            A_FlagDualWielding.IsChecked = flags.DualWielding;
            A_FlagDeliveryTaskItem.IsChecked = flags.IsDeliveryTaskItem;
            A_FlagImbuementIngredient.IsChecked = flags.IsImbuementIngredient;
            A_FlagMinimumLevel.Value = flags.HasMinimumLevel ? (int)flags.MinimumLevel : 0;

            A_FlagImbueable.IsChecked = flags.Imbueable != null;
            A_FlagImbueableSlotCount.Value = (flags.Imbueable != null && flags.Imbueable.HasSlotCount) ? (int)flags.Imbueable.SlotCount : 0;

            A_FlagProficiency.IsChecked = flags.Proficiency != null;
            A_FlagProficiencyId.Value = (flags.Proficiency != null && flags.Proficiency.HasProficiencyId) ? (int)flags.Proficiency.ProficiencyId : 0;

            A_FlagWeaponType.SelectedIndex = flags.HasWeaponType ? (int)flags.WeaponType : 0;

            A_FlagRestrictVocMonk.IsChecked = flags.RestrictToVocation.Contains(VOCATION.Monk);
            if (flags.RestrictToVocation != null)
            {
                A_FlagRestrictVocAny.IsChecked = false;
                A_FlagRestrictVocNone.IsChecked = false;
                A_FlagRestrictVocKnight.IsChecked = false;
                A_FlagRestrictVocPaladin.IsChecked = false;
                A_FlagRestrictVocSorcerer.IsChecked = false;
                A_FlagRestrictVocDruid.IsChecked = false;
                A_FlagRestrictVocPromoted.IsChecked = false;
                foreach (var profession in flags.RestrictToVocation)
                {
                    if (profession == VOCATION.Any)
                        A_FlagRestrictVocAny.IsChecked = true;
                    else if (profession == VOCATION.None)
                        A_FlagRestrictVocNone.IsChecked = true;
                    else if (profession == VOCATION.Knight)
                        A_FlagRestrictVocKnight.IsChecked = true;
                    else if (profession == VOCATION.Paladin)
                        A_FlagRestrictVocPaladin.IsChecked = true;
                    else if (profession == VOCATION.Sorcerer)
                        A_FlagRestrictVocSorcerer.IsChecked = true;
                    else if (profession == VOCATION.Druid)
                        A_FlagRestrictVocDruid.IsChecked = true;
                    else if (profession == VOCATION.Promoted)
                        A_FlagRestrictVocPromoted.IsChecked = true;
                }
            }

            NpcDataList.Clear();

            if (flags.Npcsaledata.Count > 0)
            {
                A_FlagNPC.IsChecked = true;
                foreach (var npcdata in flags.Npcsaledata)
                    NpcDataList.Add(npcdata);
            }
            else
                A_FlagNPC.IsChecked = false;

            A_FlagNPCData.ItemsSource = null;
            A_FlagNPCData.ItemsSource = NpcDataList;
            A_FlagTransparency.IsChecked = flags.Transparencylevel != null;
            A_FlagTopLayerIsBlendLayer.IsChecked = flags.TopLayerIsBlendLayer;
            A_FlagExtendedInformation.IsChecked = flags.ExtendedInformation;
            A_FlagTransparencyLevel.Value = (flags.Transparencylevel != null && flags.Transparencylevel.HasLevel) ? (int)flags.Transparencylevel.Level : 0;
        }

        private void A_FlagLightColorPickerChanged(object sender, RoutedPropertyChangedEventArgs<Color?> e)
        {
            foreach (var color in A_FlagLightColorPicker.AvailableColors)
            {
                if (color.Color.Value.ToString() == A_FlagLightColorPicker.SelectedColor.ToString())
                    A_FlagLightColor.Value = int.Parse(color.Name);
            }

        }

        private void A_FlagAutomapColorPickerChanged(object sender, RoutedPropertyChangedEventArgs<Color?> e)
        {
            foreach (var color in A_FlagAutomapColorPicker.AvailableColors)
            {
                if (color.Color.Value.ToString() == A_FlagAutomapColorPicker.SelectedColor.ToString())
                    A_FlagAutomapColor.Value = int.Parse(color.Name);
            }
        }

        private void A_FlagAutomapColor_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (A_FlagAutomapColor.Value == null)
                A_FlagAutomapColorPicker.SelectedColor = null;
            else if (A_FlagAutomapColor.Value == 0)
                A_FlagAutomapColorPicker.SelectedColor = Utils.Get8Bit(0);
            Utils.SafeSetColor(A_FlagAutomapColor.Value, A_FlagAutomapColorPicker);
        }

        private void A_FlagLightColor_ValueChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (A_FlagLightColor.Value == null)
                A_FlagLightColorPicker.SelectedColor = null;
            else if (A_FlagLightColor.Value == 0)
                A_FlagLightColorPicker.SelectedColor = Colors.Black;
            Utils.SafeSetColor(A_FlagLightColor.Value, A_FlagLightColorPicker);
        }

        private void FillObjectIds_Click(object sender, RoutedEventArgs e)
        {
            if (!isObjectLoaded || ObjListView.SelectedItems.Count > 1)
                return;

            int id = (int)CurrentObjectAppearance.Id;
            updatingDependentFlags = true;
            try
            {
                A_FlagMarket.IsChecked = true;
                if (A_FlagMarketCategory.SelectedIndex < 0)
                    A_FlagMarketCategory.SelectedIndex = (int)ITEM_CATEGORY.Others - 1;
                A_FlagMarketTrade.Value = id;
                A_FlagMarketShow.Value = id;
                if (IsModern)
                {
                    A_FlagCyclopedia.IsChecked = true;
                    A_FlagCyclopediaItem.Value = id;
                }
            }
            finally
            {
                updatingDependentFlags = false;
            }
            RecordDraft("fill object IDs");
        }

        private void A_FlagMarketProfession_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            A_FlagMarketProfession.SelectedIndex = -1;
        }

        private void CopyObjectFlags(object sender, RoutedEventArgs e)
        {
            if (CurrentObjectAppearance == null)
                return;
            CurrentFlags = CurrentObjectAppearance.Flags.Clone();
            StatusBar.ShowMessage($"Copied Current Object Flags.");
        }

        private void PasteObjectFlags(object sender, RoutedEventArgs e)
        {
            if (CurrentFlags != null && CurrentObjectAppearance != null)
            {
                restoringDraft = true;
                try
                {
                    CurrentObjectAppearance.Flags = CurrentFlags.Clone();
                    LoadCurrentObjectAppearances();
                }
                finally
                {
                    restoringDraft = false;
                }
                RecordDraft("paste flags");
                StatusBar.ShowMessage($"Pasted Object Flags.");
            }
            else
                StatusBar.ShowMessage($"Copy Flags First.");
        }

        private void ObjectSave_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrentObject();
        }

        private bool SaveCurrentObject()
        {
            if (ObjListView.SelectedItem is not ShowList item || !isObjectLoaded)
                return false;
            if (ObjListView.SelectedItems.Count > 1)
                return SaveBatchFlags();

            var (group, _) = ObjectGroup;
            var original = FindAppearance(item.Id);
            if (original == null)
                return false;
            if (original.FrameGroup.Count == 0 && !hasPropertyChanges)
                return true;

            if (!CommitBoundsTable())
                return false;

            bool emptyDraft = IsModern && original.FrameGroup.Count == 0 &&
                CurrentObjectAppearance.FrameGroup.Count == 1 &&
                CurrentSpriteInfo.SpriteId.Count == 1 && CurrentSpriteInfo.SpriteId[0] == EmptyDraftSlot;

            using var edit = BeginProjectEdit("save object");
            var flags = CurrentObjectAppearance.Flags;
            SaveCommonFlags(CurrentObjectAppearance);
            SaveWingsOffset(flags);
            if (IsLegacy)
            {
                SaveLegacyFlags(flags);
            }
            else
            {
                SaveModernFlags(flags);
                if (!emptyDraft && FillEmptyTextureSlots())
                {
                    RefreshFrameList();
                    InternalUpdateThingPreview();
                }
                var oldAlpha = original.Flags?.Transparencylevel?.Level ?? 0;
                if (!emptyDraft && oldAlpha != (flags.Transparencylevel?.Level ?? 0))
                    SetObjectTransparency(CurrentObjectAppearance, (byte)oldAlpha);
            }

            var saved = CurrentObjectAppearance.Clone();
            if (emptyDraft) saved.FrameGroup.Clear();
            if (original.Equals(saved))
            {
                hasPropertyChanges = false;
                ResetDraftHistory();
                return true;
            }
            loadedAppearance = saved;
            group[group.IndexOf(original)] = loadedAppearance;
            hasPropertyChanges = false;
            if (item.Id != CurrentObjectAppearance.Id)
            {
                item.Id = CurrentObjectAppearance.Id;
                FillObjectGaps(ObjectMenu.SelectedIndex);
                UpdateShowList(ObjectMenu.SelectedIndex, item.Id);
            }
            A_FullInfo.Text = loadedAppearance.ToString();
            ResetDraftHistory();
            StatusBar.ShowMessage("Saved Current Object.");
            return true;
        }

        private static string GetFlagName(Appearance appearance)
        {
            return appearance.HasName
                ? appearance.Name
                : appearance.Flags?.Market?.Name ?? "";
        }

        private static void SetFlagName(Appearance appearance, string name)
        {
            if (name != GetFlagName(appearance))
                appearance.Name = name;
        }

        private void SaveCommonFlags(Appearance target)
        {
            var flags = target.Flags;
            SetFlagName(target, A_FlagName.Text);

            if (target.HasDescription || !string.IsNullOrWhiteSpace(A_FlagDescription.Text))
                target.Description = A_FlagDescription.Text;

            var topOrder = new[] { A_FlagNoTopOrder, A_FlagGround, A_FlagClip, A_FlagBottom, A_FlagTop }
                .FirstOrDefault(choice => choice.IsChecked == true);
            if (topOrder != null && topOrder != GetTopOrder(flags))
                SetTopOrder(flags, topOrder);

            if (flags.Bank != null)
                flags.Bank.Waypoints = (uint)A_FlagGroundSpeed.Value;

            if ((bool)A_FlagContainer.IsChecked)
                flags.Container = true;
            else if (flags.HasContainer)
                flags.ClearContainer();

            if ((bool)A_FlagCumulative.IsChecked)
                flags.Cumulative = true;
            else if (flags.HasCumulative)
                flags.ClearCumulative();

            if ((bool)A_FlagUsable.IsChecked)
                flags.Usable = true;
            else if (flags.HasUsable)
                flags.ClearUsable();

            if ((bool)A_FlagForceuse.IsChecked)
                flags.Forceuse = true;
            else if (flags.HasForceuse)
                flags.ClearForceuse();

            if ((bool)A_FlagMultiuse.IsChecked)
                flags.Multiuse = true;
            else if (flags.HasMultiuse)
                flags.ClearMultiuse();

            var writeMode = new[] { A_FlagNoWrite, A_FlagWrite, A_FlagWriteOnce }
                .FirstOrDefault(choice => choice.IsChecked == true);
            if (writeMode != null && writeMode != GetWriteMode(flags))
                SetWriteMode(flags, writeMode);
            if (flags.Write != null)
                flags.Write.MaxTextLength = (uint)A_FlagMaxTextLength.Value;
            if (flags.WriteOnce != null)
                flags.WriteOnce.MaxTextLengthOnce = (uint)A_FlagMaxTextLengthOnce.Value;

            if ((bool)A_FlagLiquidpool.IsChecked)
                flags.Liquidpool = true;
            else if (flags.HasLiquidpool)
                flags.ClearLiquidpool();

            if ((bool)A_FlagUnpass.IsChecked)
                flags.Unpass = true;
            else if (flags.HasUnpass)
                flags.ClearUnpass();

            if ((bool)A_FlagUnmove.IsChecked)
                flags.Unmove = true;
            else if (flags.HasUnmove)
                flags.ClearUnmove();

            if ((bool)A_FlagUnsight.IsChecked)
                flags.Unsight = true;
            else if (flags.HasUnsight)
                flags.ClearUnsight();

            if ((bool)A_FlagAvoid.IsChecked)
                flags.Avoid = true;
            else if (flags.HasAvoid)
                flags.ClearAvoid();

            if ((bool)A_FlagNoMoveAnimation.IsChecked)
                flags.NoMovementAnimation = true;

            else if (flags.HasNoMovementAnimation)
                flags.ClearNoMovementAnimation();

            if ((bool)A_FlagTake.IsChecked)
                flags.Take = true;
            else if (flags.HasTake)
                flags.ClearTake();

            if ((bool)A_FlagLiquidcontainer.IsChecked)
                flags.Liquidcontainer = true;
            else if (flags.HasLiquidcontainer)
                flags.ClearLiquidcontainer();

            if ((bool)A_FlagHang.IsChecked)
                flags.Hang = true;
            else if (flags.HasHang)
                flags.ClearHang();

            if ((bool)A_FlagRotate.IsChecked)
                flags.Rotate = true;
            else if (flags.HasRotate)
                flags.ClearRotate();

            if ((bool)A_FlagLight.IsChecked)
            {
                flags.Light = new AppearanceFlagLight
                {
                    Brightness = (uint)A_FlagLightBrightness.Value,
                    Color = (uint)A_FlagLightColor.Value
                };
            }
            else
                flags.Light = null;

            if ((bool)A_FlagDontHide.IsChecked)
                flags.DontHide = true;
            else if (flags.HasDontHide)
                flags.ClearDontHide();

            if ((bool)A_FlagTranslucent.IsChecked)
                flags.Translucent = true;
            else if (flags.HasTranslucent)
                flags.ClearTranslucent();

            if (A_FlagShift.IsChecked == true && (!IsLegacy || loadedVersion.HasFlag("Displaced")))
            {
                flags.Shift = new AppearanceFlagShift
                {
                    X = (int)A_FlagShiftX.Value,
                    Y = (int)A_FlagShiftY.Value
                };
                if (IsLegacy && loadedVersion.GetFlagInfo("Displaced")?.Version == 3)
                {
                    flags.Shift.A = (int)A_FlagShiftA.Value;
                    flags.Shift.B = (int)A_FlagShiftB.Value;
                }
            }
            else
                flags.Shift = null;

            if ((bool)A_FlagHeight.IsChecked)
            {
                flags.Height = new AppearanceFlagHeight
                {
                    Elevation = (uint)A_FlagElevation.Value,
                };
            }
            else flags.Height = null;

            if ((bool)A_FlagLyingObject.IsChecked)
                flags.LyingObject = true;
            else if (flags.HasLyingObject)
                flags.ClearLyingObject();

            if ((bool)A_FlagAnimateAlways.IsChecked)
                flags.AnimateAlways = true;
            else if (flags.HasAnimateAlways)
                flags.ClearAnimateAlways();

            if ((bool)A_FlagAutomap.IsChecked)
            {
                flags.Automap = new AppearanceFlagAutomap
                {
                    Color = (uint)A_FlagAutomapColor.Value,
                };
            }
            else flags.Automap = null;

            if ((bool)A_FlagLenshelp.IsChecked)
            {
                flags.Lenshelp = new AppearanceFlagLenshelp
                {
                    Id = (uint)A_FlagLenshelpId.SelectedIndex + 1100
                };
            }
            else flags.Lenshelp = null;

            if ((bool)A_FlagFullGround.IsChecked)
                flags.Fullbank = true;
            else if (flags.HasFullbank)
                flags.ClearFullbank();

            if ((bool)A_FlagIgnoreLook.IsChecked)
                flags.IgnoreLook = true;
            else if (flags.HasIgnoreLook)
                flags.ClearIgnoreLook();

            if ((bool)A_FlagClothes.IsChecked)
            {
                flags.Clothes = new AppearanceFlagClothes
                {
                    Slot = (uint)A_FlagClothesSlot.SelectedIndex
                };
            }
            else flags.Clothes = null;

            if ((bool)A_FlagDefaultAction.IsChecked)
            {
                flags.DefaultAction = new AppearanceFlagDefaultAction
                {
                    Action = (PLAYER_ACTION)A_FlagDefaultActionType.SelectedIndex
                };
            }
            else flags.DefaultAction = null;

            if (A_FlagMarket.IsChecked == true && (!IsLegacy || loadedVersion.HasFlag("Market")))
            {
                var previousMarket = flags.Market;
                flags.Market = new AppearanceFlagMarket
                {
                    Category = (ITEM_CATEGORY)(A_FlagMarketCategory.SelectedIndex + 1),
                    TradeAsObjectId = (uint)A_FlagMarketTrade.Value,
                    ShowAsObjectId = (uint)A_FlagMarketShow.Value,
                    MinimumLevel = (uint)A_FlagMarketlevel.Value,
                };
                if (previousMarket?.HasName == true)
                    flags.Market.Name = previousMarket.Name;
                if (IsLegacy)
                    flags.Market.Vocation = (VOCATION)LegacyMarketProfession.SelectedIndex;
                else
                    SaveMarketVocations(flags.Market);
            }
            else
                flags.Market = null;

            if ((bool)A_FlagWrap.IsChecked)
                flags.Wrap = true;
            else if (flags.HasWrap)
                flags.ClearWrap();

            if ((bool)A_FlagUnwrap.IsChecked)
                flags.Unwrap = true;
            else if (flags.HasUnwrap)
                flags.ClearUnwrap();

            if ((bool)A_FlagTopeffect.IsChecked)
                flags.Topeffect = true;
            else if (flags.HasTopeffect)
                flags.ClearTopeffect();
        }

        private void SaveMarketVocations(AppearanceFlagMarket market)
        {
                if ((bool)A_FlagProfessionAny.IsChecked) market.RestrictToVocation.Add(VOCATION.Any);
                if ((bool)A_FlagProfessionNone.IsChecked) market.RestrictToVocation.Add(VOCATION.None);
                if ((bool)A_FlagProfessionKnight.IsChecked) market.RestrictToVocation.Add(VOCATION.Knight);
                if ((bool)A_FlagProfessionPaladin.IsChecked) market.RestrictToVocation.Add(VOCATION.Paladin);
                if ((bool)A_FlagProfessionSorcerer.IsChecked) market.RestrictToVocation.Add(VOCATION.Sorcerer);
                if ((bool)A_FlagProfessionDruid.IsChecked) market.RestrictToVocation.Add(VOCATION.Druid);
                if ((bool)A_FlagProfessionPromoted.IsChecked) market.RestrictToVocation.Add(VOCATION.Promoted);
        }

        private void SaveLegacyFlags(AppearanceFlags flags)
        {
            if (A_FlagHookSouth.IsChecked == true && loadedVersion.HasFlag("HooksSouth"))
                flags.HookSouth = true;
            else if (flags.HasHookSouth)
                flags.ClearHookSouth();

            if (A_FlagHookEast.IsChecked == true && loadedVersion.HasFlag("HooksEast"))
                flags.HookEast = true;
            else if (flags.HasHookEast)
                flags.ClearHookEast();

            if (LegacyShowCharges.IsChecked == true && loadedVersion.HasFlag("ShowCharges"))
                flags.Wearout = true;
            else if ((flags.HasWearout))
                flags.ClearWearout();

        }

        private void SaveWingsOffset(AppearanceFlags flags)
        {
            if (A_FlagWingsOffset.IsChecked == true && (IsModern || loadedVersion.HasFlag("WingsOffset"))) {
                flags.WingsOffset = new() {
                    NorthX = (int)A_FlagWingsNorthX.Value,
                    NorthY = (int)A_FlagWingsNorthY.Value,
                    EastX = (int)A_FlagWingsEastX.Value,
                    EastY = (int)A_FlagWingsEastY.Value,
                    SouthX = (int)A_FlagWingsSouthX.Value,
                    SouthY = (int)A_FlagWingsSouthY.Value,
                    WestX = (int)A_FlagWingsWestX.Value,
                    WestY = (int)A_FlagWingsWestY.Value,
                };
            } else
                flags.WingsOffset = null;

        }

        private void SaveModernFlags(AppearanceFlags flags)
        {
            if ((bool)A_FlagShowOffSocket.IsChecked)
                flags.ShowOffSocket = true;
            else
                flags.ClearShowOffSocket();

            if ((bool)A_FlagReportable.IsChecked)
                flags.Reportable = true;
            else
                flags.ClearReportable();

            if ((bool)A_FlagReverseAddonEast.IsChecked)
                flags.ReverseAddonsEast = true;
            else
                flags.ClearReverseAddonsEast();

            if ((bool)A_FlagReverseAddonWest.IsChecked)
                flags.ReverseAddonsWest = true;
            else
                flags.ClearReverseAddonsWest();

            if ((bool)A_FlagReverseAddonNorth.IsChecked)
                flags.ReverseAddonsNorth = true;
            else
                flags.ClearReverseAddonsNorth();

            if ((bool)A_FlagReverseAddonSouth.IsChecked)
                flags.ReverseAddonsSouth = true;
            else
                flags.ClearReverseAddonsSouth();

            if ((bool)A_FlagWearOut.IsChecked)
                flags.Wearout = true;
            else
                flags.ClearWearout();

            if ((bool)A_FlagClockExpire.IsChecked)
                flags.Clockexpire = true;
            else
                flags.ClearClockexpire();

            if ((bool)A_FlagExpire.IsChecked)
                flags.Expire = true;
            else
                flags.ClearExpire();

            if ((bool)A_FlagExpireStop.IsChecked)
                flags.Expirestop = true;
            else
                flags.ClearExpirestop();

            if ((bool)A_FlagUpgradeClassification.IsChecked)
            {
                flags.Upgradeclassification = new AppearanceFlagUpgradeClassification
                {
                    UpgradeClassification = (uint)A_FlagUpgradeClassificationAmount.Value
                };
            }

            else flags.Upgradeclassification = null;

            if ((bool)A_FlagHook.IsChecked)
            {
                flags.Hook = new AppearanceFlagHook
                {
                    Direction = (HOOK_TYPE)(A_FlagHookType.SelectedIndex + 1)
                };
            }
            else flags.Hook = null;

            if ((bool)A_FlagDecoItemKit.IsChecked)
                flags.DecoItemKit = true;
            else if (flags.HasDecoItemKit)
                flags.ClearDecoItemKit();

            if ((bool)A_FlagChangedToExpire.IsChecked)
            {
                flags.Changedtoexpire = new AppearanceFlagChangedToExpire
                {
                    FormerObjectTypeid = (uint)A_FlagChangedToExpireId.Value
                };
            }
            else flags.Changedtoexpire = null;

            if ((bool)A_FlagCorpse.IsChecked)
                flags.Corpse = true;
            else if (flags.HasCorpse)
                flags.ClearCorpse();

            if ((bool)A_FlagPlayerCorpse.IsChecked)
                flags.PlayerCorpse = true;
            else if (flags.HasPlayerCorpse)
                flags.ClearPlayerCorpse();

            if ((bool)A_FlagCyclopedia.IsChecked)
            {
                flags.Cyclopediaitem = new AppearanceFlagCyclopedia
                {
                    CyclopediaType = (uint)A_FlagCyclopediaItem.Value
                };
            }
            else flags.Cyclopediaitem = null;

            if ((bool)A_FlagAmmo.IsChecked)
                flags.Ammo = true;
            else if (flags.HasAmmo)
                flags.ClearAmmo();

            flags.Npcsaledata.Clear();
            if ((bool)A_FlagNPC.IsChecked)
            {
                foreach (var npcdata in NpcDataList)
                {
                    flags.Npcsaledata.Add(npcdata);
                }
            }

            if (A_FlagTopLayerIsBlendLayer.IsChecked == true)
                flags.TopLayerIsBlendLayer = true;
            else
                flags.ClearTopLayerIsBlendLayer();

            if (A_FlagExtendedInformation.IsChecked == true)
                flags.ExtendedInformation = true;
            else
                flags.ClearExtendedInformation();

            if ((bool)A_FlagTransparency.IsChecked)
            {
                flags.Transparencylevel = new AppearanceFlagTransparencyLevel
                {
                    Level = (uint)A_FlagTransparencyLevel.Value
                };
            }
            else
                flags.Transparencylevel = null;

            if ((bool)A_FlagSkillWheelGem.IsChecked)
            {
                flags.SkillwheelGem = new AppearanceFlagSkillWheelGem
                {
                    GemQualityId = (uint)A_FlagGemQualityId.Value,
                    VocationId = (uint)A_FlagGemVocationId.Value
                };
            }
            else
                flags.SkillwheelGem = null;

            if ((bool)A_FlagDualWielding.IsChecked)
                flags.DualWielding = true;
            else if (flags.HasDualWielding)
                flags.ClearDualWielding();

            if (A_FlagDeliveryTaskItem.IsChecked == true)
                flags.IsDeliveryTaskItem = true;
            else
                flags.ClearIsDeliveryTaskItem();

            if (A_FlagImbuementIngredient.IsChecked == true)
                flags.IsImbuementIngredient = true;
            else
                flags.ClearIsImbuementIngredient();

            if ((bool)A_FlagImbueable.IsChecked)
                flags.Imbueable = new AppearanceFlagImbueable
                {
                    SlotCount = (uint)A_FlagImbueableSlotCount.Value
                };
            else
                flags.Imbueable = null;

            if ((bool)A_FlagProficiency.IsChecked)
                flags.Proficiency = new AppearanceFlagProficiency
                {
                    ProficiencyId = (uint)A_FlagProficiencyId.Value
                };
            else
                flags.Proficiency = null;

            if (A_FlagMinimumLevel.Value > 0)
                flags.MinimumLevel = (uint)A_FlagMinimumLevel.Value;
            else if (flags.HasMinimumLevel)
                flags.ClearMinimumLevel();

            if (A_FlagWeaponType.SelectedIndex > 0)
                flags.WeaponType = (WEAPON_TYPE)A_FlagWeaponType.SelectedIndex;
            else if (flags.HasWeaponType)
                flags.ClearWeaponType();

            flags.RestrictToVocation.Clear();
            if ((bool)A_FlagRestrictVocAny.IsChecked) flags.RestrictToVocation.Add(VOCATION.Any);
            if ((bool)A_FlagRestrictVocNone.IsChecked) flags.RestrictToVocation.Add(VOCATION.None);
            if ((bool)A_FlagRestrictVocKnight.IsChecked) flags.RestrictToVocation.Add(VOCATION.Knight);
            if ((bool)A_FlagRestrictVocPaladin.IsChecked) flags.RestrictToVocation.Add(VOCATION.Paladin);
            if ((bool)A_FlagRestrictVocSorcerer.IsChecked) flags.RestrictToVocation.Add(VOCATION.Sorcerer);
            if ((bool)A_FlagRestrictVocDruid.IsChecked) flags.RestrictToVocation.Add(VOCATION.Druid);
            if ((bool)A_FlagRestrictVocMonk.IsChecked) flags.RestrictToVocation.Add(VOCATION.Monk);
            if ((bool)A_FlagRestrictVocPromoted.IsChecked) flags.RestrictToVocation.Add(VOCATION.Promoted);
        }
    }
}
