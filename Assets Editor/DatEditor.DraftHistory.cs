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
    private bool updatingPhaseControls;
    private DispatcherOperation? pendingGridEdit;

    private void TrackPropertyChanges()
    {
        propertyFields = Utils.GetLogicalChildCollection<Control>(PropertiesTab)
            .Concat(IsModern ? Utils.GetLogicalChildCollection<Control>(A_FlagWingsCoords) : [])
            .Where(control => !string.IsNullOrEmpty(control.Name))
            .Select(control => (control, control switch
            {
                CheckBox => ToggleButton.IsCheckedProperty,
                ComboBox => Selector.SelectedIndexProperty,
                IntegerUpDown => IntegerUpDown.ValueProperty,
                TextBox => TextBox.TextProperty,
                _ => null
            }))
            .Where(field => field.Item2 != null).ToArray();

        PropertiesTab.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(PropertyChanged));
        PropertiesTab.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(PropertyChanged));
        PropertiesTab.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(PropertyChanged));
        PropertiesTab.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(PropertyChanged));
        PropertiesTab.AddHandler(IntegerUpDown.ValueChangedEvent, new RoutedPropertyChangedEventHandler<object>(PropertyChanged));
        if (IsModern)
        {
            A_FlagWingsCoords.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(PropertyChanged));
            A_FlagWingsCoords.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(PropertyChanged));
            A_FlagWingsCoords.AddHandler(IntegerUpDown.ValueChangedEvent, new RoutedPropertyChangedEventHandler<object>(PropertyChanged));
        }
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

    private void PropertyChanged(object sender, RoutedEventArgs e)
    {
        if (isObjectLoaded && !restoringDraft && propertyFields.Any(field => field.Control == e.OriginalSource))
            RecordDraft("properties");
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
        NpcDataList.Select(npc => npc.Clone()).ToArray(), (int)SprGroupSlider.Value,
        (int)SprFramesSlider.Value, hasPropertyChanges);

    private void ResetDraftHistory()
    {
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
            SprGroupSlider.Value = state.Group;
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
