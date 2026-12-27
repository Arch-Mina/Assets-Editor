using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Assets_Editor.Audio;
using Google.Protobuf.Collections;

namespace Assets_Editor;

public partial class SoundWindow
{
    private static void Heading(Panel parent, string label) =>
        parent.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 14, 0, 4), TextWrapping = TextWrapping.Wrap });

    private static TextBox Field(Panel parent, string label, object value)
    {
        if (label != null)
            Heading(parent, label);
        var box = new TextBox { Text = Convert.ToString(value, CultureInfo.InvariantCulture) };
        parent.Children.Add(box);
        return box;
    }

    private static uint Number(TextBox field, string name) =>
        uint.TryParse(field.Text, out uint value) ? value :
            throw new InvalidDataException($"Enter a non-negative integer for {name}.");

    private static ComboBox Options<T>(Panel parent, string label, T value) where T : struct, Enum
    {
        Heading(parent, label);
        var box = new ComboBox { ItemsSource = Enum.GetValues<T>().Append(value).Distinct(), SelectedItem = value };
        parent.Children.Add(box);
        return box;
    }

    private static Button ButtonFor(Panel parent, string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(4, 3, 0, 3),
            HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 2, 10, 2),
            Style = (Style)Application.Current.FindResource("MaterialDesignOutlinedButton") };
        button.Click += (_, _) => action();
        parent.Children.Add(button);
        return button;
    }

    private ComboBox Reference(Panel parent, string label, uint id, bool effect = false)
    {
        if (label != null)
            Heading(parent, label);
        var row = new DockPanel();
        parent.Children.Add(row);
        var options = catalog.Entries(effect ? 1 : 0).Cast<ISoundEntry>().OrderBy(x => x.Id).ToArray();
        var box = new ComboBox { ItemsSource = options.Select(Label).ToArray(), IsEditable = true,
            MaxDropDownHeight = 340, MaxWidth = 440, HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 250 };
        VirtualizingPanel.SetIsVirtualizing(box, true);
        box.SelectedIndex = Array.FindIndex(options, x => x.Id == id);
        if (box.SelectedIndex < 0 && id != 0)
            box.Text = id.ToString();
        box.Tag = options;
        Button play = null;
        play = ButtonFor(row, "▶", () => Try(() =>
        {
            if (activeButton == play && preview.Active)
            {
                preview.Stop();
                UpdatePlayback();
                return;
            }
            StopPlayback();
            activeButton = play;
            uint selected = ReadReference(box);
            var source = options.Single(x => x.Id == selected);
            ShowTimeline(source);
            preview.Play(source);
            play.Content = "■";
        }));
        row.Children.Add(box);
        return box;
    }

    private static uint ReadReference(ComboBox box)
    {
        if (uint.TryParse(box.Text.Trim().Split(' ')[0], out uint id) &&
            ((ISoundEntry[])box.Tag).Any(x => x.Id == id))
            return id;
        throw new InvalidDataException("Select an existing ID from the list.");
    }

    private void VariationFields(string label, Variation range, bool positive)
    {
        Heading(Form, label);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        Form.Children.Add(row);
        var min = Field(row, null, range.Min);
        min.Width = 100;
        row.Children.Add(new TextBlock { Text = "  –  ", VerticalAlignment = VerticalAlignment.Center });
        var max = Field(row, null, range.Max);
        max.Width = 100;
        readForm += () =>
        {
            static float Parse(TextBox field) =>
                float.TryParse(field.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    && float.IsFinite(value) ? value : throw new InvalidDataException("Enter a valid decimal number.");
            float low = Parse(min), high = Parse(max);
            if (low < 0 || positive && low == 0 || high < low)
                throw new InvalidDataException($"Invalid {label} range.");
            range.Min = low;
            range.Max = high;
        };
    }

    private void EffectForm(Effect effect)
    {
        var type = Options(Form, "Effect type", effect.Type);
        VariationFields("Pitch multiplier · min / max", effect.Pitch ??= new Variation(), true);
        VariationFields("Volume multiplier · min / max", effect.Volume ??= new Variation(), false);
        var random = new CheckBox { Content = "Choose a random variant on each play",
            IsChecked = effect.Random != null, Margin = new Thickness(0, 18, 0, 4) };
        Form.Children.Add(random);
        var singlePanel = new StackPanel();
        var randomPanel = new StackPanel();
        Form.Children.Add(singlePanel);
        Form.Children.Add(randomPanel);
        var single = Reference(singlePanel, "Clip", effect.Single?.ClipId ?? effect.Random?.ClipIds.FirstOrDefault() ?? 0);
        var variants = effect.Random ?? new RandomClips();
        Repeater(randomPanel, "Variants", variants.ClipIds, () => effect.Single?.ClipId ?? 0, (row, id) =>
        {
            var choice = Reference(row, null, id);
            return () => ReadReference(choice);
        }, () => random.IsChecked == true);
        void Toggle()
        {
            singlePanel.Visibility = random.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
            randomPanel.Visibility = random.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }
        Toggle();
        random.Click += (_, _) => Toggle();
        readForm += () =>
        {
            effect.Type = (EffectType)type.SelectedItem;
            if (random.IsChecked == true)
            {
                if (variants.ClipIds.Count == 0)
                    throw new InvalidDataException("Add at least one variant.");
                effect.Random = variants;
                effect.Single = null;
            }
            else
            {
                (effect.Single ??= new SingleClip()).ClipId = ReadReference(single);
                effect.Random = null;
            }
        };
    }

    private void Repeater<T>(Panel parent, string label, RepeatedField<T> target, Func<T> create,
        Func<DockPanel, T, Func<T>> render, Func<bool> enabled = null)
    {
        Heading(parent, label);
        var rows = new StackPanel();
        parent.Children.Add(rows);
        void Append(T entry)
        {
            var row = new DockPanel();
            rows.Children.Add(row);
            ButtonFor(row, "×", () => rows.Children.Remove(row));
            row.Tag = render(row, entry);
        }
        foreach (var entry in target)
            Append(entry);
        ButtonFor(parent, "+ Add", () => Append(create()));
        readForm += () =>
        {
            if (enabled != null && !enabled())
                return;
            var values = rows.Children.Cast<DockPanel>().Select(r => ((Func<T>)r.Tag)()).ToArray();
            target.Clear();
            target.Add(values);
        };
    }

    private readonly Dictionary<DelayedEffect, TextBox> delayFields = new(ReferenceEqualityComparer.Instance);

    private void AmbienceForm(Ambience ambience)
    {
        var loop = Reference(Form, "Background loop", ambience.LoopId);
        readForm += () => ambience.LoopId = ReadReference(loop);
        Repeater(Form, "Delayed effects · seconds / effect", ambience.Layers,
            () => new DelayedEffect { DelaySeconds = 30 }, (row, layer) =>
            {
                var delay = Field(row, null, layer.DelaySeconds);
                delay.Width = 68;
                delayFields[layer] = delay;
                var choice = Reference(row, null, layer.EffectId, true);
                return () =>
                {
                    layer.DelaySeconds = Number(delay, "Delay");
                    if (layer.DelaySeconds == 0 || layer.DelaySeconds > int.MaxValue / 1000)
                        throw new InvalidDataException("Delay must be between 1 and 2147483 seconds.");
                    layer.EffectId = ReadReference(choice);
                    return layer;
                };
            });
    }

    private void GroupForm(ItemAmbience group)
    {
        CheckBox member = null;
        if (item is uint selected)
        {
            member = new CheckBox
            {
                Content = $"Include item #{selected} {MainWindow.appearances.Object.FirstOrDefault(x => x.Id == selected)?.Name}",
                Margin = new Thickness(0, 14, 0, 0),
                IsChecked = group.ItemIds.Contains(selected)
            };
            Form.Children.Add(member);
        }
        var distance = Field(Form, "Maximum distance in tiles (blank for client default)",
            group.HasMaxDistance ? group.MaxDistance.ToString() : "");
        updatingScene = true;
        VisibleItems.Value = (int)Math.Min(34u, group.Thresholds.Min(t => (uint?)t.Count) ?? 1);
        updatingScene = false;
        Repeater(Form, "Loops · minimum visible items / clip", group.Thresholds,
            () => new Threshold { Count = 1 }, (row, threshold) =>
            {
                var count = Field(row, null, threshold.Count);
                count.Width = 68;
                var choice = Reference(row, null, threshold.LoopId);
                return () =>
                {
                    threshold.Count = Number(count, "Minimum visible items");
                    threshold.LoopId = ReadReference(choice);
                    return threshold;
                };
            });
        readForm += () =>
        {
            if (group.Thresholds.Count == 0 || group.Thresholds.DistinctBy(t => t.Count).Count() != group.Thresholds.Count)
                throw new InvalidDataException("Add at least one loop and use different item counts.");
            if (string.IsNullOrWhiteSpace(distance.Text))
                group.ClearMaxDistance();
            else
                group.MaxDistance = Number(distance, "Maximum distance");
        };
        membership = member;
        if (member != null)
            member.Click += (_, _) =>
            {
                if (member.IsChecked == true) IncludeItems([item.Value]);
                else { group.ItemIds.Remove(item.Value); RefreshMembers(); }
            };
        RefreshMembers();
    }

}
