using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Assets_Editor.Audio;
using Google.Protobuf;
using Microsoft.Win32;

namespace Assets_Editor;

public partial class SoundWindow : Window
{
    private readonly SoundCatalog catalog;
    private readonly SoundPreview preview;
    private uint? item;
    private int section;
    private bool updating;
    private Clip[] extraClips = [];
    private Row current;
    private ISoundEntry draft;
    private Action readForm;
    private IList Records => catalog.Entries(section);
    private SoundBank Bank => catalog.Bank;

    private sealed class Row(ISoundEntry entry, string label)
    {
        public ISoundEntry Entry = entry;
        public string Label { get; set; } = label;
    }

    internal SoundWindow(DatEditor owner, SoundCatalog catalog, uint? item = null, uint? group = null)
    {
        InitializeComponent();
        Owner = owner;
        this.catalog = catalog;
        this.item = item;
        preview = new SoundPreview(catalog, message => Status.Text = message);
        SetupSession();
        Folder.Text = catalog.Folder;
        section = item == null ? 0 : 3;
        Reload(Bank.Groups.FirstOrDefault(g => g.Id == group) ??
            Bank.Groups.FirstOrDefault(g => item.HasValue && g.ItemIds.Contains(item.Value)));
    }

    private static ISoundEntry Copy(ISoundEntry entry)
    {
        var message = (IMessage)entry;
        return (ISoundEntry)message.Descriptor.Parser.ParseFrom(message.ToByteArray());
    }

    private string Label(ISoundEntry entry)
    {
        string description = entry switch
        {
            Clip c => c.Label,
            Effect e => $"{e.Type} · " + (e.Single != null ? $"#{e.Single.ClipId}" : $"{e.Random?.ClipIds.Count} variants"),
            Music m => $"{m.Type} · #{m.ClipId}",
            Ambience a => $"Loop #{a.LoopId} · {a.Layers.Count} layers",
            ItemAmbience g => $"{g.ItemIds.Count} items · {g.Thresholds.Count} loops" +
                (item.HasValue && g.ItemIds.Contains(item.Value) ? " ✓" : ""),
            _ => ""
        };
        return $"{entry.Id}   {description}";
    }

    private void Reload(ISoundEntry target = null, bool reset = true)
    {
        updating = true;
        Sections.SelectedIndex = section;
        if (reset)
            Search.Clear();
        string query = Search.Text.Trim();
        var rows = Records.Cast<ISoundEntry>().OrderBy(x => x.Id).Select(x => new Row(x, Label(x)))
            .Where(x => x.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                x.Entry is ItemAmbience group && uint.TryParse(query, out uint id) && group.ItemIds.Contains(id)).ToList();
        Entries.ItemsSource = rows;
        Entries.SelectedItem = rows.FirstOrDefault(r => ReferenceEquals(r.Entry, target)) ?? rows.FirstOrDefault();
        if (Entries.SelectedItem != null)
            Entries.ScrollIntoView(Entries.SelectedItem);
        updating = false;
        Display();
    }

    private void Display()
    {
        StopPlayback();
        extraClips = [];
        SetupPanels();
        current = Entries.SelectedItem as Row;
        SaveButton.IsEnabled = DeleteButton.IsEnabled = DuplicateButton.IsEnabled = PlayButton.IsEnabled = current != null;
        SceneOptions.Visibility = Simulation.Visibility = section == 3 ? Visibility.Visible : Visibility.Collapsed;
        SceneOptions.IsEnabled = current != null;
        Form.Children.Clear();
        delayFields.Clear();
        Scroller.ScrollToHome();
        draft = null;
        RefreshScene();
        if (current == null)
            return;

        draft = Copy(current.Entry);
        var id = Field(Form, "ID", draft.Id);
        readForm = () => draft.Id = Number(id, "ID");
        switch (draft)
        {
            case Clip clip: ClipForm(clip); break;
            case Effect effect: EffectForm(effect); break;
            case Ambience ambience: AmbienceForm(ambience); break;
            case ItemAmbience group: GroupForm(group); break;
            case Music music:
                var type = Options(Form, "Playback mode", music.Type);
                var sound = Reference(Form, "Music clip", music.ClipId);
                readForm += () =>
                {
                    music.Type = (MusicType)type.SelectedItem;
                    music.ClipId = ReadReference(sound);
                };
                break;
        }
        ShowTimeline(draft);
    }

    private bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception ex) { preview.Stop(); Status.Text = ex.Message; return false; }
    }

    private bool Commit() => current == null || Try(() =>
    {
        readForm();
        bool adding = !Records.Contains(current.Entry);
        if (adding || draft.Id != current.Entry.Id)
        {
            if (Records.Cast<ISoundEntry>().Any(x => x.Id == draft.Id))
                throw new InvalidDataException($"ID {draft.Id} is already in use.");
            if (!adding) catalog.UpdateReferences(current.Entry, draft.Id);
        }
        var committed = Copy(draft);
        if (adding) Records.Add(committed);
        else Records[Records.IndexOf(current.Entry)] = committed;
        foreach (var clip in extraClips)
        {
            clip.Id = Bank.Clips.Max(c => c.Id) + 1;
            while (clip.Id == 0 || Bank.Clips.Any(c => c.Id == clip.Id)) clip.Id++;
            Bank.Clips.Add(clip);
        }
        catalog.Record();
        current.Entry = committed;
        current.Label = Label(draft);
    });

    private void ChangeSection(object sender, SelectionChangedEventArgs e)
    {
        if (catalog == null || updating || e.OriginalSource != Sections)
            return;
        section = Sections.SelectedIndex;
        Reload();
    }

    private void SelectEntry(object sender, SelectionChangedEventArgs e)
    {
        if (updating || e.OriginalSource != Entries)
            return;
        if (current != null && !Records.Contains(current.Entry))
            Reload((Entries.SelectedItem as Row)?.Entry);
        else
            Display();
    }

    private void Filter(object sender, TextChangedEventArgs e)
    {
        if (!updating && catalog != null)
            Reload(current?.Entry, false);
    }

    private void Add(object sender, RoutedEventArgs e)
    {
        ISoundEntry entry = section switch
        {
            0 => new Clip(),
            1 => new Effect { Single = new SingleClip(), Pitch = new Variation(), Volume = new Variation() },
            2 => new Ambience(),
            3 => new ItemAmbience { Thresholds = { new Threshold { Count = 1 } } },
            _ => new Music { Type = MusicType.Music }
        };
        if (entry is ItemAmbience group && item.HasValue)
            group.ItemIds.Add(item.Value);
        Insert(entry);
    }

    private void Insert(ISoundEntry entry)
    {
        var used = Records.Cast<ISoundEntry>().Select(x => x.Id).ToHashSet();
        entry.Id = used.DefaultIfEmpty().Max() + 1;
        while (entry.Id == 0 || used.Contains(entry.Id))
            entry.Id++;
        Reload();
        var row = new Row(entry, $"{entry.Id}   New (unsaved)");
        var rows = (List<Row>)Entries.ItemsSource;
        rows.Add(row);
        updating = true;
        Entries.Items.Refresh();
        updating = false;
        Entries.SelectedItem = row;
        Entries.ScrollIntoView(row);
    }

    private void Duplicate(object sender, RoutedEventArgs e)
    {
        Insert(Copy(current.Entry));
    }

    private void Delete(object sender, RoutedEventArgs e)
    {
        if (!Records.Contains(current.Entry))
        {
            Reload();
            return;
        }
        if (!Try(() => catalog.UpdateReferences(current.Entry, null)))
            return;
        if (MessageBox.Show(this, $"Remove entry {current.Entry.Id} from the catalog?", Title,
            MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            return;
        Records.Remove(current.Entry);
        catalog.Record();
        Reload();
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        if (Commit())
        {
            Reload(current.Entry);
            Status.Text = "Entry saved in this project.";
        }
    }

    private void Listen(object sender, RoutedEventArgs e)
    {
        if (preview.Active)
        {
            preview.TogglePause();
            return;
        }
        if (current != null)
            Try(() =>
            {
                readForm();
                double previousZoom = zoom;
                double previousOrigin = origin;
                bool sameEntry = timelineSource == draft;
                preview.Stop();
                ShowTimeline(draft);
                if (sameEntry)
                {
                    zoom = previousZoom;
                    origin = previousOrigin;
                }
                preview.Play(draft, section == 3 ? VisibleCount : 1);
            });
    }

    private void Stop(object sender, RoutedEventArgs e)
    {
        preview.Stop();
        UpdatePlayback();
    }

    private bool masterMuted;

    private void ToggleMasterMute(object sender, RoutedEventArgs e)
    {
        masterMuted = !masterMuted;
        MasterVolumeIcon.Kind = masterMuted ? MaterialDesignThemes.Wpf.PackIconKind.VolumeOff :
            MaterialDesignThemes.Wpf.PackIconKind.VolumeHigh;
        MasterMute.ToolTip = masterMuted ? "Unmute preview" : "Mute preview";
        preview.Gain = masterMuted ? 0 : (float)VolumeSlider.Value;
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (preview != null)
            preview.Gain = masterMuted ? 0 : (float)e.NewValue;
    }

    private void ClipForm(Clip clip)
    {
        var file = Field(Form, "File in sounds folder · drop an OGG here to replace", clip.Filename);
        var original = Field(Form, "Original file name (optional)", clip.OriginalFilename);
        setClip = path =>
        {
            file.Text = catalog.Import(path);
            original.Text = Path.GetFileName(path);
            ShowTimeline(new Clip { Filename = file.Text });
        };
        var stream = new CheckBox { Content = "Stream from disk", IsChecked = clip.IsStream, Margin = new Thickness(0,12,0,12) };
        Form.Children.Add(stream);
        ButtonFor(Form, "Import OGG…", () =>
        {
            var dialog = new OpenFileDialog { Filter = "OGG Vorbis|*.ogg" };
            if (dialog.ShowDialog(this) == true)
                Try(() => setClip(dialog.FileName));
        });
        readForm += () =>
        {
            if (file.Text != clip.Filename && !File.Exists(catalog.Source(file.Text)))
                throw new InvalidDataException("Choose an existing OGG file or import one.");
            if (string.IsNullOrWhiteSpace(file.Text))
                throw new InvalidDataException("Import an OGG clip first.");
            clip.Filename = file.Text;
            if (original.Text != clip.OriginalFilename)
            {
                if (original.Text.Length == 0) clip.ClearOriginalFilename();
                else clip.OriginalFilename = original.Text;
            }
            if (clip.IsStream != stream.IsChecked)
                clip.IsStream = stream.IsChecked == true;
        };
        Heading(Form, "Used by");
        foreach (var effect in Bank.Effects.Where(e => e.Single?.ClipId == clip.Id || e.Random?.ClipIds.Contains(clip.Id) == true))
            Link(1, effect);
        foreach (var ambient in Bank.Ambiences.Where(a => a.LoopId == clip.Id))
            Link(2, ambient);
        foreach (var group in Bank.Groups.Where(g => g.Thresholds.Any(t => t.LoopId == clip.Id)))
            Link(3, group);
        foreach (var music in Bank.Tracks.Where(m => m.ClipId == clip.Id))
            Link(4, music);
    }

    private void Link(int target, ISoundEntry entry) =>
        ButtonFor(Form, $"{((TabItem)Sections.Items[target]).Header}   {Label(entry)}", () =>
        {
            if (Commit())
            {
                section = target;
                Reload(entry);
            }
        });
}
