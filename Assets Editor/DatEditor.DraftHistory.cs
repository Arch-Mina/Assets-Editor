using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Tibia.Protobuf.Appearances;
using Xceed.Wpf.Toolkit;
using TextBox = System.Windows.Controls.TextBox;

namespace Assets_Editor;

public partial class DatEditor
{
    private sealed record Draft(Appearance Object, object?[] Values, AppearanceFlagNPC[] Npcs,
        int Group, int Frame, bool Changed);

    private (Control Control, DependencyProperty Property)[] propertyFields = [];
    private Draft? currentDraft;
    private bool restoringDraft;
    private DispatcherOperation? pendingGridEdit;

    private void TrackPropertyChanges()
    {
        FrameworkElement[] panels = [PropertiesTab, ShiftRow, HeightRow, ClientFlagsTab, OtClientFlagsTab];
        propertyFields = panels.SelectMany(panel => Utils.GetLogicalChildCollection<Control>(panel))
            .Where(control => !string.IsNullOrEmpty(control.Name))
            .Select(control => (control, control switch
            {
                ToggleButton => ToggleButton.IsCheckedProperty,
                ComboBox => Selector.SelectedIndexProperty,
                IntegerUpDown => IntegerUpDown.ValueProperty,
                TextBox => TextBox.TextProperty,
                _ => null
            }))
            .Where(field => field.Item2 != null).ToArray();

        foreach (var panel in panels)
        {
            panel.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(PropertyChanged));
            panel.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(PropertyChanged));
            panel.AddHandler(IntegerUpDown.ValueChangedEvent, new RoutedPropertyChangedEventHandler<object>(PropertyChanged));
        }
        PropertiesTab.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(PropertyChanged));
        PropertiesTab.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(PropertyChanged));
        A_FlagNPCData.RowEditEnding += (_, e) =>
        {
            if (e.EditAction == DataGridEditAction.Commit)
                ScheduleGridEdit();
        };
        A_FlagNPCData.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Delete)
                ScheduleGridEdit();
        };
    }

    private bool updatingDependentFlags;

    private ITEM_CATEGORY? WeaponMarketCategory() => (WEAPON_TYPE)A_FlagWeaponType.SelectedIndex switch
    {
        WEAPON_TYPE.Sword => ITEM_CATEGORY.Swords,
        WEAPON_TYPE.Axe => ITEM_CATEGORY.Axes,
        WEAPON_TYPE.Club => ITEM_CATEGORY.Clubs,
        WEAPON_TYPE.Fist => ITEM_CATEGORY.FistWeapons,
        WEAPON_TYPE.Bow or WEAPON_TYPE.Crossbow or WEAPON_TYPE.Throw => ITEM_CATEGORY.DistanceWeapons,
        WEAPON_TYPE.WandRod => ITEM_CATEGORY.WandsRods,
        _ => null
    };

    private void SelectMarketCategory(bool weaponChanged)
    {
        ITEM_CATEGORY? category = weaponChanged ? WeaponMarketCategory() : A_FlagClothesSlot.SelectedIndex switch
        {
            1 => ITEM_CATEGORY.HelmetsHats,
            2 => ITEM_CATEGORY.Amulets,
            3 => ITEM_CATEGORY.Containers,
            4 => ITEM_CATEGORY.Armors,
            5 => ITEM_CATEGORY.Shields,
            6 when IsModern => WeaponMarketCategory(),
            7 => ITEM_CATEGORY.Legs,
            8 => ITEM_CATEGORY.Boots,
            9 => ITEM_CATEGORY.Rings,
            10 => ITEM_CATEGORY.Ammunition,
            _ => null
        };
        if (category is { } match)
            A_FlagMarketCategory.SelectedIndex = (int)match - 1;
    }

    private void PropertyChanged(object sender, RoutedEventArgs e)
    {
        if (!isObjectLoaded || restoringDraft || updatingDependentFlags ||
            !propertyFields.Any(field => field.Control == e.OriginalSource))
            return;

        // The newly checked radio button records both sides of the switch.
        if (e.OriginalSource is RadioButton { GroupName: "WriteMode", IsChecked: false })
            return;

        updatingDependentFlags = true;
        try
        {
            if (MarketGroup.Visibility == Visibility.Visible &&
                (e.OriginalSource == A_FlagClothesSlot || e.OriginalSource == A_FlagWeaponType))
                SelectMarketCategory(e.OriginalSource == A_FlagWeaponType);

            if (e.OriginalSource is CheckBox { IsChecked: true } selected &&
                (selected == A_FlagContainer || selected == A_FlagLiquidpool || selected == A_FlagLiquidcontainer))
            {
                if (selected != A_FlagContainer) A_FlagContainer.IsChecked = false;
                if (selected != A_FlagLiquidpool) A_FlagLiquidpool.IsChecked = false;
                if (selected != A_FlagLiquidcontainer) A_FlagLiquidcontainer.IsChecked = false;
            }

            if (e.OriginalSource == A_FlagWrap && A_FlagWrap.IsChecked == true)
                A_FlagUnwrap.IsChecked = false;
            else if (e.OriginalSource == A_FlagUnwrap && A_FlagUnwrap.IsChecked == true)
                A_FlagWrap.IsChecked = false;

            if (IsModern || loadedVersion.HasFlag("Usable"))
            {
                if (e.OriginalSource == A_FlagUsable && A_FlagUsable.IsChecked == false)
                {
                    A_FlagForceuse.IsChecked = false;
                    A_FlagMultiuse.IsChecked = false;
                }
                else if (e.OriginalSource is CheckBox { IsChecked: true } check &&
                         (check == A_FlagForceuse || check == A_FlagMultiuse))
                    A_FlagUsable.IsChecked = true;
            }
        }
        finally
        {
            updatingDependentFlags = false;
        }
        RecordDraft("properties");
        if (e.OriginalSource == A_FlagTopLayerIsBlendLayer && !IsOutfitsMenuOpened())
        {
            UpdateBlendOptions();
            InternalUpdateThingPreview();
        }
        if (e.OriginalSource == A_FlagElevation || e.OriginalSource == A_FlagHeight)
            UpdateElevationPreview(e.OriginalSource == A_FlagElevation);
        if (e.OriginalSource == A_FlagShift || e.OriginalSource == A_FlagShiftX || e.OriginalSource == A_FlagShiftY)
            DrawBounds();
        if (e.OriginalSource == A_FlagReverseAddonNorth || e.OriginalSource == A_FlagReverseAddonEast ||
            e.OriginalSource == A_FlagReverseAddonSouth || e.OriginalSource == A_FlagReverseAddonWest)
            InternalUpdateThingPreview();
        if (e.OriginalSource == A_FlagAnimateAlways && animationPreviewTimer.IsEnabled)
            RestartAnimationPreviewTimer();
    }

    private void ScheduleGridEdit()
    {
        if (!isObjectLoaded || restoringDraft || pendingGridEdit != null)
            return;
        pendingGridEdit = Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(() =>
        {
            pendingGridEdit = null;
            RecordDraft("properties");
        }));
    }

    private Draft CaptureDraft() => new(CurrentObjectAppearance.Clone(),
        propertyFields.Select(field => field.Control.GetValue(field.Property)).ToArray(),
        NpcDataList.Select(npc => npc.Clone()).ToArray(), CurrentGroupIndex,
        (int)SprFramesSlider.Value, hasPropertyChanges);

    private void ResetDraftHistory()
    {
        StopTemporaryElevationPreview();
        pendingGridEdit?.Abort();
        pendingGridEdit = null;
        if (restoringDraft)
            return;
        history.DiscardLocal();
        currentDraft = isObjectLoaded ? CaptureDraft() : null;
    }

    private void RecordDraft(string name = "texture")
    {
        if (!isObjectLoaded || restoringDraft || currentDraft is not { } before)
            return;
        var after = CaptureDraft();
        if (before.Object.Equals(after.Object) && before.Values.SequenceEqual(after.Values) &&
            before.Npcs.SequenceEqual(after.Npcs))
            return;

        hasPropertyChanges = true;
        after = after with { Changed = true };
        currentDraft = after;
        history.Add(name, () => RestoreDraft(before), () => RestoreDraft(after), local: true);
    }

    private void RestoreDraft(Draft state)
    {
        StopTemporaryElevationPreview();
        restoringDraft = true;
        try
        {
            StopAnimationPreview();
            isObjectLoaded = false;
            CurrentObjectAppearance = state.Object.Clone();
            LoadCurrentObjectAppearances();
            for (int i = 0; i < propertyFields.Length; i++)
            {
                var (control, property) = propertyFields[i];
                control.SetCurrentValue(property, state.Values[i]);
            }
            NpcDataList.Clear();
            NpcDataList.AddRange(state.Npcs.Select(npc => npc.Clone()));
            A_FlagNPCData.Items.Refresh();
            ChangeGroupType(state.Group);
            SprFramesSlider.Value = state.Frame;
            hasPropertyChanges = state.Changed;
            currentDraft = state;
            InternalUpdateThingPreview();
        }
        finally
        {
            restoringDraft = false;
        }
    }
}
