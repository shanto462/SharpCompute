// Original SharpCompute sample (MIT).
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SharpCompute.Samples.Brawler.Game;

/// <summary>
/// The game around a <see cref="World"/>: the title, the banners, the storm (lightning and
/// thunder), game over and the cleared stage, and starting again. Deterministic, like the world.
/// </summary>
public sealed class GameSession
{
    private const string Controls = "ARROWS MOVE   Z ATTACK   X JUMP   C SPECIAL";

    private readonly List<GameEventAt> _events = [];
    private uint _storm = 0x68E31DA4u;
    private float _nextThunder = 6f;
    private float _endTime;
    private int _steps;

    public GameSession()
    {
        World = new World();
        Banner = new Banner("BREAKWATER", Controls, 5f);
    }

    public World World { get; private set; }

    public Banner? Banner { get; private set; }

    /// <summary>Seconds the current banner has been showing.</summary>
    public float BannerTime { get; private set; }

    /// <summary>The lightning, 0 dark … 1 the brightest flash.</summary>
    public float Lightning { get; private set; }

    private float _lightningAge = 99f;

    /// <summary>Simulated seconds since the session started.</summary>
    public float Time => _steps * Tuning.StepSeconds;

    /// <summary>True after the boss is beaten and the banner is up; an attack starts over.</summary>
    public bool Finished { get; private set; }

    /// <summary>0 black … 1 fully visible: fades in at the start and out at game over.</summary>
    public float Fade => World.GameOver ? MathF.Max(0.45f, 1f - (_endTime * 0.5f)) : MathF.Min(1f, World.Time * 2f);

    /// <summary>This step's events: the world's and the storm's, for sound.</summary>
    public IReadOnlyList<GameEventAt> Events => _events;

    public IReadOnlyList<ParticleBurst> Bursts => World.Bursts;

    public void Step(InputState input)
    {
        _steps++;
        BannerTime += Tuning.StepSeconds;

        if (Banner is { } banner && BannerTime > banner.Seconds)
        {
            Banner = null;
        }

        Storm();

        if ((World.GameOver || Finished) && _endTime > 1.5f && input.Attack)
        {
            World = new World();
            Finished = false;
            _endTime = 0f;
            Show(new Banner("BREAKWATER", Controls, 4f));
            return;
        }

        // The world keeps its events until TakeEffects; only this step's are new.
        int seen = World.Events.Count;
        World.Step(input);

        for (int i = seen; i < World.Events.Count; i++)
        {
            GameEventAt e = World.Events[i];
            _events.Add(e);

            switch (e.Event)
            {
                case GameEvent.BossAppears:
                    Show(new Banner("HARBORMASTER", "THE BOSS OF " + Stage.Name, 3f));
                    break;
                case GameEvent.GameOver:
                    Show(new Banner("GAME OVER", $"SCORE {World.Score}   PRESS Z TO TRY AGAIN", float.PositiveInfinity));
                    break;
            }
        }

        if (World.GameOver || World.StageCleared)
        {
            _endTime += Tuning.StepSeconds;

            if (World.StageCleared && !Finished && _endTime > 1.5f)
            {
                Finished = true;
                Show(new Banner(Stage.Name + " CLEARED", $"SCORE {World.Score}   PRESS Z TO PLAY AGAIN", float.PositiveInfinity));
            }
        }
    }

    /// <summary>Forgets the events and bursts the renderer and the sound have used.</summary>
    public void TakeEffects()
    {
        _events.Clear();
        World.ClearEffects();
    }

    private void Show(Banner banner)
    {
        Banner = banner;
        BannerTime = 0f;
    }

    /// <summary>Lightning every 7 to 15 seconds: a double flash, then thunder.</summary>
    private void Storm()
    {
        _lightningAge += Tuning.StepSeconds;
        float t = _lightningAge;
        Lightning = t < 0.08f ? 1f - (t / 0.16f) : t < 0.14f ? 0.15f : t < 0.22f ? 0.8f : MathF.Max(0f, 0.8f - ((t - 0.22f) * 1.6f));

        if (Time < _nextThunder)
        {
            return;
        }

        _lightningAge = 0f;
        _storm ^= _storm << 13;
        _storm ^= _storm >> 17;
        _storm ^= _storm << 5;
        _nextThunder = Time + 7f + ((_storm & 0xFFFF) / 65536f * 8f);
        _events.Add(new GameEventAt(GameEvent.Thunder, new Vector2(World.CameraLeft + (Tuning.ViewWidth / 2f), 40f)));
    }
}
