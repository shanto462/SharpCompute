// Original SharpCompute sample (MIT).
using System;
using System.Collections.Generic;
using SharpCompute.Samples.Audio;
using SharpCompute.Samples.Brawler.Game;

namespace SharpCompute.Samples.Brawler;

/// <summary>
/// Breakwater's sound: the blows, the storm and a driving harbor theme, all synthesized on the GPU
/// once at startup (<see cref="ChipSynth"/>) and played through <see cref="AudioPlayer"/>. Without
/// an audio device (or with <c>--mute</c>) everything here is a silent no-op.
/// </summary>
public sealed class GameAudio : IDisposable
{
    private readonly AudioPlayer? _player;
    private readonly Dictionary<GameEvent, AudioClip> _effects = [];
    private readonly AudioClip? _theme;
    private readonly AudioClip? _finale;
    private bool _finaleStarted;

    public GameAudio(GraphicsDevice device, bool mute)
    {
        if (mute || !AudioPlayer.IsSupported)
        {
            return;
        }

        using ChipSynth synth = new(device);

        foreach ((GameEvent e, ToneSpec tone) in Effects)
        {
            _effects[e] = synth.Render(tone);
        }

        _theme = synth.Render(Theme());
        _finale = synth.Render(Finale());
        _player = new AudioPlayer { MasterVolume = 0.5f };
        _player.PlayLoop(_theme, 0.5f);
    }

    /// <summary>Sound effects for the game's events: original tones, not presets.</summary>
    public static IReadOnlyList<(GameEvent Event, ToneSpec Tone)> Effects { get; } =
    [
        // A whoosh of air.
        (GameEvent.Swing, new ToneSpec(Waveform.Noise, 2600f, 900f, 0.07f, new Envelope(0.01f, 0.05f, 0f, 0.02f), Volume: 0.12f)),
        // A smack.
        (GameEvent.Hit, new ToneSpec(Waveform.Noise, 1800f, 300f, 0.06f, new Envelope(0f, 0.05f, 0.1f, 0.03f), Volume: 0.35f)),
        // A heavy thud with a low punch under it.
        (GameEvent.HeavyHit, new ToneSpec(Waveform.Square, 160f, 50f, 0.12f, new Envelope(0f, 0.1f, 0.2f, 0.05f), Volume: 0.32f, DutySweep: 0.2f)),
        // A body hitting wet planks.
        (GameEvent.Knockdown, new ToneSpec(Waveform.Noise, 500f, 90f, 0.16f, new Envelope(0f, 0.14f, 0.1f, 0.08f), Volume: 0.32f)),
        // A grip.
        (GameEvent.Grab, new ToneSpec(Waveform.Pulse25, 220f, 330f, 0.06f, new Envelope(0f, 0.05f, 0.3f, 0.03f), Volume: 0.18f)),
        // Up and over.
        (GameEvent.Throw, new ToneSpec(Waveform.Triangle, 200f, 620f, 0.18f, new Envelope(0f, 0.15f, 0.3f, 0.05f), Volume: 0.3f)),
        // A cheerful bite.
        (GameEvent.Food, new ToneSpec(Waveform.Pulse25, 660f, 1320f, 0.16f, new Envelope(0f, 0.1f, 0.5f, 0.12f), Volume: 0.25f, VibratoHz: 20f, VibratoDepth: 0.02f)),
        // Coins: a bright chime a fifth up.
        (GameEvent.Coins, new ToneSpec(Waveform.Square, 1318.5f, 1975.5f, 0.12f, new Envelope(0f, 0.08f, 0.5f, 0.2f), Volume: 0.2f, DutySweep: -0.3f)),
        // A pipe picked up: a metallic ring.
        (GameEvent.Weapon, new ToneSpec(Waveform.Triangle, 1100f, 1050f, 0.25f, new Envelope(0f, 0.2f, 0.3f, 0.25f), Volume: 0.28f, VibratoHz: 30f, VibratoDepth: 0.01f)),
        // Splintering wood.
        (GameEvent.Break, new ToneSpec(Waveform.Noise, 3000f, 400f, 0.2f, new Envelope(0f, 0.18f, 0.1f, 0.06f), Volume: 0.34f)),
        // Riva is hurt: a falling buzz.
        (GameEvent.PlayerHurt, new ToneSpec(Waveform.Saw, 330f, 140f, 0.16f, new Envelope(0f, 0.14f, 0.2f, 0.05f), Volume: 0.2f)),
        // The spinning attack: a rising whirl.
        (GameEvent.Special, new ToneSpec(Waveform.Pulse12, 300f, 1200f, 0.35f, new Envelope(0.01f, 0.25f, 0.4f, 0.1f), Volume: 0.24f, VibratoHz: 24f, VibratoDepth: 0.05f)),
        // The screen is clear: two quick rising notes.
        (GameEvent.Go, new ToneSpec(Waveform.Square, 880f, 1760f, 0.3f, new Envelope(0f, 0.15f, 0.5f, 0.2f), Volume: 0.2f, DutySweep: 0.25f)),
        // The boss arrives: a low horn.
        (GameEvent.BossAppears, new ToneSpec(Waveform.Saw, 98f, 92f, 1.2f, new Envelope(0.1f, 0.6f, 0.6f, 0.4f), Volume: 0.3f, VibratoHz: 5f, VibratoDepth: 0.02f)),
        (GameEvent.StageClear, new ToneSpec(Waveform.Triangle, 659.25f, 1318.5f, 0.8f, new Envelope(0.01f, 0.4f, 0.6f, 0.6f), Volume: 0.4f)),
        (GameEvent.GameOver, new ToneSpec(Waveform.Triangle, 392f, 98f, 1.4f, new Envelope(0.02f, 1.0f, 0.3f, 0.4f), Volume: 0.35f)),
        // Thunder rolling in from the sea.
        (GameEvent.Thunder, new ToneSpec(Waveform.Noise, 260f, 40f, 1.8f, new Envelope(0.02f, 1.4f, 0.2f, 0.6f), Volume: 0.4f)),
    ];

    /// <summary>Silences everything (the M key) without stopping the music.</summary>
    public bool Muted
    {
        get => _player is { MasterVolume: 0f };
        set
        {
            if (_player is not null)
            {
                _player.MasterVolume = value ? 0f : 0.5f;
            }
        }
    }

    /// <summary>Plays the sounds for this frame's events; <paramref name="cameraX"/> pans them by where they happen on screen.</summary>
    public void Play(IReadOnlyList<GameEventAt> events, float cameraX, bool finished)
    {
        if (_player is null)
        {
            return;
        }

        int played = 0;

        foreach (GameEventAt e in events)
        {
            // Many blows in one frame would just be louder, not clearer.
            if (played++ < 5 && _effects.TryGetValue(e.Event, out AudioClip? clip))
            {
                float pan = Math.Clamp(((e.Position.X - cameraX) / Tuning.ViewWidth * 2f) - 1f, -0.8f, 0.8f);
                _player.Play(clip, 1f, e.Event == GameEvent.Thunder ? 0f : pan);
            }
        }

        if (finished && !_finaleStarted && _finale is not null)
        {
            _finaleStarted = true;
            _player.PlayLoop(_finale, 0.55f);
        }
        else if (!finished && _finaleStarted && _theme is not null)
        {
            _finaleStarted = false;
            _player.PlayLoop(_theme, 0.5f);
        }
    }

    public void Dispose()
    {
        // The player first, so no voice is reading a clip when the clips go.
        _player?.Dispose();

        foreach (AudioClip clip in _effects.Values)
        {
            clip.Dispose();
        }

        _theme?.Dispose();
        _finale?.Dispose();
    }

    /// <summary>
    /// "Pier Nine", an original 8-bar theme in E minor at 132 BPM: a driving bass in eighths, a
    /// pulse lead with a syncopated hook, a soft triangle pad, and noise drums (kick, snare, hats).
    /// </summary>
    public static Song Theme()
    {
        // Em, C, D, B, Em, C, Am, B (bass roots).
        int[] roots = [40, 36, 38, 35, 40, 36, 33, 35];
        int[][] chords = [[64, 67, 71], [60, 64, 67], [62, 66, 69], [59, 63, 66], [64, 67, 71], [60, 64, 67], [57, 60, 64], [59, 63, 66]];
        List<Note> bass = [], pad = [], lead = [], kick = [], snare = [], hats = [];

        for (int bar = 0; bar < 8; bar++)
        {
            float start = bar * 4f;

            for (int i = 0; i < 8; i++)
            {
                bass.Add(new Note(roots[bar] + (i % 2 == 1 ? 12 : 0), start + (i * 0.5f), 0.42f, i % 2 == 0 ? 1f : 0.7f));
                hats.Add(new Note(108, start + (i * 0.5f) + 0.25f, 0.04f, i % 2 == 0 ? 0.5f : 0.8f));
            }

            foreach (int pitch in chords[bar])
            {
                pad.Add(new Note(pitch, start, 3.8f, 0.6f));
            }

            kick.Add(new Note(30, start, 0.12f));
            kick.Add(new Note(30, start + 2f, 0.12f));
            kick.Add(new Note(30, start + 2.75f, 0.1f, 0.7f));
            snare.Add(new Note(84, start + 1f, 0.1f));
            snare.Add(new Note(84, start + 3f, 0.1f));
        }

        (int Pitch, float Start, float Length)[] hook =
        [
            (64, 0f, 1.5f), (67, 1.5f, 0.5f), (69, 2f, 1f), (71, 3f, 1f), (69, 4f, 1.5f), (67, 5.5f, 0.5f), (64, 6f, 2f),
            (62, 8f, 1.5f), (64, 9.5f, 0.5f), (66, 10f, 1f), (67, 11f, 1f), (66, 12f, 2f), (62, 14f, 1f), (59, 15f, 1f),
            (64, 16f, 1.5f), (67, 17.5f, 0.5f), (71, 18f, 1f), (74, 19f, 1f), (72, 20f, 1.5f), (71, 21.5f, 0.5f), (67, 22f, 2f),
            (69, 24f, 1.5f), (67, 25.5f, 0.5f), (66, 26f, 1f), (64, 27f, 1f), (63, 28f, 2f), (66, 30f, 1f), (71, 31f, 1f),
        ];

        foreach ((int pitch, float start, float length) in hook)
        {
            lead.Add(new Note(pitch, start, length * 0.92f, 0.85f));
        }

        return new Song(132f, 32f,
        [
            new SongChannel(Waveform.Triangle, new Envelope(0.005f, 0.12f, 0.6f, 0.05f), 0.34f, bass),
            new SongChannel(Waveform.Triangle, new Envelope(0.3f, 0.8f, 0.5f, 0.4f), 0.06f, pad),
            new SongChannel(Waveform.Pulse25, new Envelope(0.01f, 0.2f, 0.55f, 0.12f), 0.11f, lead),
            new SongChannel(Waveform.Noise, new Envelope(0f, 0.09f, 0f, 0.03f), 0.22f, kick),
            new SongChannel(Waveform.Noise, new Envelope(0f, 0.08f, 0.05f, 0.04f), 0.12f, snare),
            new SongChannel(Waveform.Noise, new Envelope(0f, 0.025f, 0f, 0.01f), 0.04f, hats),
        ]);
    }

    /// <summary>A short, bright loop in E major for the cleared pier.</summary>
    public static Song Finale()
    {
        int[][] chords = [[64, 68, 71], [69, 73, 76], [71, 75, 78], [64, 68, 71]];
        List<Note> arpeggio = [], bass = [];

        for (int bar = 0; bar < 4; bar++)
        {
            bass.Add(new Note(chords[bar][0] - 24, bar * 4f, 3.5f));

            for (int i = 0; i < 12; i++)
            {
                arpeggio.Add(new Note(chords[bar][i % 3] + (i / 3 % 2 == 1 ? 12 : 0), (bar * 4f) + (i / 3f), 0.3f, 0.7f));
            }
        }

        return new Song(120f, 16f,
        [
            new SongChannel(Waveform.Triangle, new Envelope(0.02f, 0.3f, 0.7f, 0.3f), 0.3f, bass),
            new SongChannel(Waveform.Pulse25, Envelope.Pluck, 0.14f, arpeggio),
        ]);
    }
}
