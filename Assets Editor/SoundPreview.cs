using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Assets_Editor.Audio;

internal sealed class SoundPreview(SoundCatalog catalog, Action<string> status)
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<WaveOutEvent, VorbisWaveReader> voices = new();
    private readonly List<DispatcherTimer> timers = new();
    internal sealed class Track
    {
        public volatile bool Muted;
    }

    private readonly List<Track> tracks = [];

    public Track TrackAt(int index)
    {
        while (tracks.Count <= index)
            tracks.Add(new Track());
        return tracks[index];
    }

    public void ResetTracks() => tracks.Clear();

    public void MoveTrack(int from, int to)
    {
        var track = tracks[from];
        tracks.RemoveAt(from);
        tracks.Insert(to, track);
    }

    private volatile float gain = 0.5f;
    public float Gain { set => gain = value; }

    private readonly System.Diagnostics.Stopwatch elapsed = new();
    public bool Active => voices.Count > 0;
    public bool Paused => Active && !elapsed.IsRunning;
    private double offset;
    public double Seconds => offset + elapsed.Elapsed.TotalSeconds;
    private readonly Dictionary<Track, (Clip Clip, float Pitch, float Volume)> variants = [];
    private bool preparingPaused;
    public event Action<Clip, double, bool, float, int> Started;

    public void TogglePause()
    {
        if (Paused)
        {
            foreach (var voice in voices.Keys) voice.Play();
            elapsed.Start();
        }
        else
        {
            elapsed.Stop();
            foreach (var voice in voices.Keys) voice.Pause();
        }
    }

    public void Stop()
    {
        elapsed.Reset();
        offset = 0;
        variants.Clear();
        foreach (var timer in timers)
            timer.Stop();
        timers.Clear();
        foreach (var voice in voices.Keys.ToArray())
            Release(voice);
        status("");
    }

    private void Release(WaveOutEvent voice)
    {
        if (!voices.Remove(voice, out var reader))
            return;
        voice.Dispose();
        reader.Dispose();
    }

    public void Play(ISoundEntry entry, uint count = 1) => StartAt(entry, count, 0, false);

    public void Seek(ISoundEntry entry, uint count, double seconds)
    {
        bool pause = !Active || Paused;
        var selected = variants.ToArray();
        StartAt(entry, count, seconds, pause, selected);
    }

    private void StartAt(ISoundEntry entry, uint count, double seconds, bool pause,
        KeyValuePair<Track, (Clip Clip, float Pitch, float Volume)>[] selected = null)
    {
        Stop();
        offset = Math.Max(0, seconds);
        preparingPaused = pause;
        if (selected != null)
            foreach (var pair in selected) variants.Add(pair.Key, pair.Value);
        try
        {
            switch (entry)
            {
                case Clip clip: Start(clip); break;
                case Music music: Start(Find(music.ClipId)); break;
                case Effect effect: PlayEffect(effect); break;
                case ItemAmbience group:
                    var threshold = group.AtCount(count) ??
                        throw new InvalidDataException("Too few visible items for this group.");
                    Start(Find(threshold.LoopId), true);
                    break;
                case Ambience ambience:
                    Start(Find(ambience.LoopId), true);
                    foreach (var (layer, index) in ambience.Layers.Select((value, i) => (value, i + 1)))
                    {
                        var track = TrackAt(index);
                        double period = layer.DelaySeconds;
                        if (period <= 0) continue;
                        double previous = Math.Floor(offset / period) * period;
                        double due = previous + period;
                        if (previous > 0)
                            PlayEffect(catalog.Bank.Effects.Single(e => e.Id == layer.EffectId), index, previous, true);
                        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                        timer.Tick += (_, _) =>
                        {
                            if (Paused || Seconds < due) return;
                            double start = due;
                            due += period;
                            variants.Remove(track);
                            try { PlayEffect(catalog.Bank.Effects.Single(e => e.Id == layer.EffectId), tracks.IndexOf(track), start); }
                            catch (Exception ex) { Stop(); status(ex.Message); }
                        };
                        timers.Add(timer);
                        timer.Start();
                    }
                    break;
            }
            if (!pause) elapsed.Start();
        }
        catch { Stop(); throw; }
        finally { preparingPaused = false; }
    }

    private Clip Find(uint id) => catalog.Bank.Clips.FirstOrDefault(c => c.Id == id)
        ?? throw new InvalidDataException($"Missing clip {id}.");

    private void PlayEffect(Effect effect, int index = 0, double start = 0, bool seeking = false)
    {
        static float Sample(Variation range) => range == null ? 1 :
            range.Min + Random.Shared.NextSingle() * (range.Max - range.Min);
        var track = TrackAt(index);
        if (!variants.TryGetValue(track, out var variant))
        {
            uint id = effect.Single?.ClipId ?? effect.Random.ClipIds[Random.Shared.Next(effect.Random.ClipIds.Count)];
            variant = (Find(id), Sample(effect.Pitch), Sample(effect.Volume));
            variants[track] = variant;
        }
        Start(variant.Clip, false, variant.Pitch, variant.Volume, index, start, seeking);
    }

    private void Start(Clip clip, bool loop = false, float pitch = 1, float volume = 1, int index = 0, double start = 0, bool seeking = false)
    {
        var reader = new VorbisWaveReader(catalog.Source(clip.Filename));
        var voice = new WaveOutEvent();
        voices.Add(voice, reader);
        double duration = reader.TotalTime.TotalSeconds;
        double position = Math.Max(0, Seconds - start) * pitch;
        if (seeking && position >= duration)
        {
            Release(voice);
            return;
        }
        if (loop && duration > 0) position %= duration;
        if (position > 0)
        {
            long frame = (long)(position * reader.WaveFormat.SampleRate);
            long lastFrame = Math.Max(0, reader.Length / reader.WaveFormat.BlockAlign - 1);
            reader.Position = Math.Min(frame, lastFrame) * reader.WaveFormat.BlockAlign;
        }
        var track = TrackAt(index);
        var source = new ClipSamples(reader, loop, pitch, () => track.Muted ? 0 : volume * gain);
        voice.Init(new WdlResamplingSampleProvider(source, 44100));
        voice.PlaybackStopped += (_, e) => dispatcher.BeginInvoke(new Action(() =>
        {
            if (!voices.ContainsKey(voice))
                return;
            Release(voice);
            if (e.Exception != null)
                status(e.Exception.Message);
            else if (voices.Count == 0)
                status("");
        }));
        if (!preparingPaused) voice.Play();
        Started?.Invoke(clip, start, loop, pitch, index);
        status($"Playing #{clip.Id} · {clip.Label}");
    }

    private sealed class ClipSamples(VorbisWaveReader reader, bool loop, float pitch, Func<float> volume) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = PreviewFormat(reader, pitch);

        private static WaveFormat PreviewFormat(VorbisWaveReader reader, float pitch)
        {
            double rate = Math.Round(reader.WaveFormat.SampleRate * pitch);
            if (!double.IsFinite(rate) || rate < 1 || rate > 768000)
                throw new InvalidDataException("Pitch is outside the preview range.");
            return WaveFormat.CreateIeeeFloatWaveFormat((int)rate, reader.WaveFormat.Channels);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int read = reader.Read(buffer, offset, count);
            while (loop && read < count)
            {
                reader.Position = 0;
                int next = reader.Read(buffer, offset + read, count - read);
                if (next == 0)
                    break;
                read += next;
            }
            float scale = volume();
            for (int i = offset; i < offset + read; i++)
                buffer[i] *= scale;
            return read;
        }
    }
}
