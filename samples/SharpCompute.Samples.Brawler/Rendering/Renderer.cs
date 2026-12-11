// Original SharpCompute sample (MIT).
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using SharpCompute.Samples.Brawler.Game;

namespace SharpCompute.Samples.Brawler.Rendering;

/// <summary>
/// Draws a <see cref="GameSession"/> with SharpCompute. Every frame the fighters are posed on the
/// CPU and written as capsule segments, with the props, lights, HUD and new particles, straight
/// into shared GPU buffers allocated once: unified memory, no uploads and no per-frame
/// allocations. A frame is one <see cref="ComputeContext"/>: step the particles, render the scene
/// at 480 × 270, and optionally upscale it into the window texture.
/// </summary>
public sealed class Renderer : IDisposable
{
    public const int Width = Tuning.ViewWidth;
    public const int Height = Tuning.ViewHeight;
    public const int MaxPuppets = 24;
    public const int MaxSprites = 32;
    public const int MaxLights = 32;
    public const int MaxParticles = 1024;
    public const int MaxGlyphs = 400;
    public const int MaxRects = 24;

    private const uint TextColor = 0xFFF0E8E0u;
    private const uint ShadowColor = 0xFF140C10u;

    private readonly ComputeContext _context;
    private readonly ReadWriteBuffer<uint> _frame;
    private readonly ReadOnlyBuffer<uint> _atlas;
    private readonly ReadOnlyBuffer<SpriteInstance> _sprites;
    private readonly ReadOnlyBuffer<Puppet> _puppets;
    private readonly ReadOnlyBuffer<Segment> _segments;
    private readonly ReadOnlyBuffer<LightSource> _lights;
    private readonly ReadWriteBuffer<Particle> _particles;
    private readonly ReadOnlyBuffer<Glyph> _glyphs;
    private readonly ReadOnlyBuffer<HudRect> _rects;
    private readonly ReadOnlyBuffer<uint> _font;
    private readonly List<(float Z, int Kind, int Index)> _order = [];
    private static readonly Comparison<(float Z, int Kind, int Index)> s_byDepth = static (a, b) =>
        a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Index.CompareTo(b.Index);

    private World? _particlesWorld;
    private int _spriteCount;
    private int _puppetCount;
    private int _lightCount;
    private int _glyphCount;
    private int _rectCount;
    private int _nextParticle;
    private uint _random = 0x6C078965u;
    private int _scoreShown = -1;
    private string _scoreText = "";

    public Renderer(GraphicsDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _context = device.CreateComputeContext();
        _frame = device.AllocateReadWriteBuffer<uint>(Width * Height);
        _atlas = device.AllocateReadOnlyBuffer<uint>(Art.BuildAtlas());
        _sprites = device.AllocateReadOnlyBuffer<SpriteInstance>(MaxSprites);
        _puppets = device.AllocateReadOnlyBuffer<Puppet>(MaxPuppets);
        _segments = device.AllocateReadOnlyBuffer<Segment>(MaxPuppets * Rig.MaxSegments);
        _lights = device.AllocateReadOnlyBuffer<LightSource>(MaxLights);
        _particles = device.AllocateReadWriteBuffer<Particle>(MaxParticles);
        _glyphs = device.AllocateReadOnlyBuffer<Glyph>(MaxGlyphs);
        _rects = device.AllocateReadOnlyBuffer<HudRect>(MaxRects);
        _font = device.AllocateReadOnlyBuffer<uint>(PixelFont.Masks);
    }

    /// <summary>The last rendered frame, 480 × 270 packed RGBA (R in the low byte).</summary>
    public ReadOnlySpan<uint> PackedFrame => _frame.AsReadOnlySpan();

    /// <summary>The last frame as <see cref="Rgba32"/> pixels, for PNG screenshots.</summary>
    public ReadOnlySpan<Rgba32> FramePixels => MemoryMarshal.Cast<uint, Rgba32>(_frame.AsReadOnlySpan());

    /// <summary>Fighters drawn in the last frame, for the stats line and the tests.</summary>
    public int PuppetCount => _puppetCount;

    /// <summary>Particles alive, for the stats line and the tests.</summary>
    public int LiveParticles
    {
        get
        {
            int live = 0;

            foreach (Particle p in _particles.AsReadOnlySpan())
            {
                live += p.Life > 0f ? 1 : 0;
            }

            return live;
        }
    }

    /// <summary>
    /// Renders <paramref name="session"/> after <paramref name="dt"/> seconds of simulation. When
    /// <paramref name="target"/> is given, the frame is also scaled up into it (whole-number scale,
    /// centered, black borders) in the same submission.
    /// </summary>
    public void Render(GameSession session, float dt, ReadWriteTexture2D<Rgba32>? target = null)
    {
        World world = session.World;

        if (!ReferenceEquals(world, _particlesWorld))
        {
            // A new game starts with no particles from the old one.
            _particles.AsSpan().Clear();
            _particlesWorld = world;
        }

        SpawnParticles(session);
        int cameraX = (int)MathF.Round(world.CameraLeft);
        float time = session.Time;
        _spriteCount = _puppetCount = _lightCount = _glyphCount = _rectCount = 0;

        Fighters(world, time, cameraX);
        Lamps(world, time, cameraX);
        Hud(session);

        RenderScene scene = new(
            _frame, _atlas, _sprites, _puppets, _segments, _lights, _particles, _glyphs, _rects, _font,
            cameraX, _spriteCount, _puppetCount, _lightCount, _glyphCount, _rectCount,
            time, session.Lightning, session.Fade);

        // One context for the renderer's lifetime: it keeps its command lists between frames, so
        // recording a frame allocates nothing once the lists have grown to fit.
        ComputeContext context = _context;

        try
        {
            context.For(MaxParticles, new StepParticles(_particles, dt));
            context.For(Width, Height, scene);

            if (target is not null)
            {
                int scale = Math.Max(1, Math.Min(target.Width / Width, target.Height / Height));
                context.ForEach(target, new UpscaleFrame(_frame, Width, Height, scale, (target.Width - (Width * scale)) / 2, (target.Height - (Height * scale)) / 2));
            }
        }
        finally
        {
            context.Execute();
        }
    }

    public void Dispose()
    {
        _context.Dispose();
        _frame.Dispose();
        _atlas.Dispose();
        _sprites.Dispose();
        _puppets.Dispose();
        _segments.Dispose();
        _lights.Dispose();
        _particles.Dispose();
        _glyphs.Dispose();
        _rects.Dispose();
        _font.Dispose();
    }

    /// <summary>
    /// The fighters, props and pickups, back to front: everything is sorted by the depth of its feet
    /// and gets its rank as its depth key, so the shader only has to keep the largest key it sees.
    /// </summary>
    private void Fighters(World world, float time, int cameraX)
    {
        _order.Clear();
        IReadOnlyList<Fighter> fighters = world.Fighters;

        for (int i = 0; i < fighters.Count; i++)
        {
            Fighter f = fighters[i];
            bool blinking = (f.State == FighterState.Defeated && !f.IsPlayer && f.StateTime > 0.4f) ||
                            (f.IsPlayer && f.Invulnerable > 0f && f.State is not (FighterState.Down or FighterState.GetUp or FighterState.Attack));

            if (blinking && ((int)(time * 16f) & 1) == 1)
            {
                continue;
            }

            if (f.X > cameraX - 80 && f.X < cameraX + Width + 80)
            {
                _order.Add((f.Z, 0, i));
            }
        }

        for (int i = 0; i < world.Props.Count; i++)
        {
            Prop p = world.Props[i];

            if (!p.Broken && p.X > cameraX - 40 && p.X < cameraX + Width + 40)
            {
                _order.Add((p.Z, 1, i));
            }
        }

        for (int i = 0; i < world.Items.Count; i++)
        {
            _order.Add((world.Items[i].Z, 2, i));
        }

        _order.Sort(s_byDepth);
        Span<Puppet> puppets = _puppets.AsSpan();
        Span<Segment> segments = _segments.AsSpan();
        Span<SpriteInstance> sprites = _sprites.AsSpan();

        for (int rank = 0; rank < _order.Count; rank++)
        {
            (_, int kind, int index) = _order[rank];
            float depth = rank;

            if (kind == 0 && _puppetCount < MaxPuppets)
            {
                Fighter f = fighters[index];
                puppets[_puppetCount] = Rig.Build(f, Poses.For(f, time), time, cameraX, depth, segments, _puppetCount * Rig.MaxSegments);
                _puppetCount++;
            }
            else if (kind == 1 && _spriteCount < MaxSprites)
            {
                Prop p = world.Props[index];
                int shake = p.FlashTime > 0f ? ((int)(time * 60f) & 1) * 2 - 1 : 0;
                sprites[_spriteCount++] = new SpriteInstance
                {
                    X = (int)p.X - cameraX - 16 + shake,
                    Y = (int)p.Z - 31,
                    Frame = (int)(p.Kind == PropKind.Crate ? Frame.Crate : Frame.Barrel),
                    Flags = p.FlashTime > 0f ? 2 : 0,
                    Scale = 2,
                    Depth = depth,
                };
            }
            else if (kind == 2 && _spriteCount < MaxSprites)
            {
                Item item = world.Items[index];
                float bob = item.H > 0f ? 0f : MathF.Sin((time * 4f) + item.X) * 1.5f;
                sprites[_spriteCount++] = new SpriteInstance
                {
                    X = (int)item.X - cameraX - 8,
                    Y = (int)(item.Z - item.H - 15f + bob),
                    Frame = (int)(item.Kind switch { ItemKind.Fish => Frame.Fish, ItemKind.Coins => Frame.Coins, _ => Frame.Pipe }),
                    Flags = 0,
                    Scale = 1,
                    Depth = depth,
                };
            }
        }
    }

    /// <summary>The lamps, the neon signs (lights and words), and the flashes where blows land.</summary>
    private void Lamps(World world, float time, int cameraX)
    {
        Span<LightSource> lights = _lights.AsSpan();
        Span<Glyph> glyphs = _glyphs.AsSpan();
        int firstSection = Math.Max(0, (cameraX - 160) / Tuning.SectionWidth);
        int lastSection = (cameraX + Width + 160) / Tuning.SectionWidth;

        for (int section = firstSection; section <= lastSection; section++)
        {
            int left = (section * Tuning.SectionWidth) - cameraX;

            if (Stage.SectionAt(section) == Section.Railing)
            {
                AddLight(lights, new Vector2(left + 159.5f, 102f), 205f, 150f, 0.75f, new Vector3(1f, 0.8f, 0.55f));
                continue;
            }

            float flicker = 1f + (0.04f * MathF.Sin((time * 13f) + section));
            AddLight(lights, new Vector2(left + 272f, 90f), 200f, 160f * flicker, 0.95f, new Vector3(1f, 0.72f, 0.42f));

            // The sign: its light, and its word in the glyph buffer, drawn by the backdrop.
            bool on = SharpCompute.Samples.Shared.PixelShading.Hash(section, (int)(time * 8f), 101u) < 0.96f;
            Vector3 neon = NeonColor(Stage.SignColorAt(section));

            if (on)
            {
                AddLight(lights, new Vector2(left + 62f, 89f), 190f, 95f, 0.6f, neon);
            }

            string word = Stage.SignAt(section);
            int textWidth = (word.Length * 8) - 2;
            uint color = on ? Rig.Pack(ToRgb(Vector3.Min(Vector3.One, (neon * 0.5f) + new Vector3(0.5f)))) : 0xFF302830u;
            Text(glyphs, word, left + 26 + ((72 - textWidth) / 2), 84, color, 2, flags: 1, shadow: false);
        }

        foreach (Flash flash in world.Flashes)
        {
            AddLight(lights, new Vector2(flash.Position.X - cameraX, flash.Position.Y), flash.Position.Y + 30f, flash.Radius, 1.4f * flash.Strength, flash.Color);
        }
    }

    private void AddLight(Span<LightSource> lights, Vector2 position, float floorY, float radius, float intensity, Vector3 color)
    {
        if (_lightCount < MaxLights && position.X > -radius && position.X < Width + radius)
        {
            lights[_lightCount++] = new LightSource
            {
                Position = new Float2(position.X, position.Y),
                Radius = radius,
                Intensity = intensity,
                Color = new Float3(color.X, color.Y, color.Z),
                FloorY = floorY,
            };
        }
    }

    private static Vector3 NeonColor(int index) => index switch
    {
        0 => new Vector3(1f, 0.3f, 0.65f),
        1 => new Vector3(0.3f, 0.9f, 1f),
        2 => new Vector3(0.45f, 1f, 0.5f),
        _ => new Vector3(1f, 0.72f, 0.25f),
    };

    private static uint ToRgb(Vector3 c) =>
        ((uint)(c.X * 255f) << 16) | ((uint)(c.Y * 255f) << 8) | (uint)(c.Z * 255f);

    /// <summary>The health bars, the score, the lives, the "GO" arrow and the banners.</summary>
    private void Hud(GameSession session)
    {
        World world = session.World;
        Span<Glyph> glyphs = _glyphs.AsSpan();
        Span<HudRect> rects = _rects.AsSpan();
        Fighter p = world.Player;

        // The player: name, lives, health, and the pipe's swings left.
        Text(glyphs, p.Stats.Name, 8, 6, 0xFF60C8F0u);
        Text(glyphs, world.Lives switch { 0 => "X0", 1 => "X1", 2 => "X2", 3 => "X3", _ => "X" + world.Lives }, 30, 6, TextColor);
        Bar(rects, 8, 14, 100, p.Health, p.Stats.Health, 0xFF40D8F0u);

        if (p.WeaponUses > 0)
        {
            Text(glyphs, "PIPE", 114, 15, 0xFFC0B0A0u);
        }

        if (world.Score != _scoreShown)
        {
            // Rebuilt only when the score changes, not every frame.
            _scoreShown = world.Score;
            _scoreText = "SCORE " + world.Score.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        }

        Text(glyphs, _scoreText, Width - 8 - (_scoreText.Length * 4), 6, TextColor);

        // The enemy last hit, under the player's bar; the boss has a long bar at the bottom.
        Fighter? boss = null;

        foreach (Fighter f in world.Fighters)
        {
            if (f.Kind == FighterKind.Boss && f.Entered)
            {
                boss = f;
            }
        }

        if (world.Target is { } target && world.TargetTime > 0f && target.Kind != FighterKind.Boss)
        {
            Text(glyphs, target.Stats.Name, 8, 25, 0xFF8080F0u);
            Bar(rects, 8, 32, 60, target.Health, target.Stats.Health, 0xFF4040E0u);
        }

        if (boss is not null)
        {
            Text(glyphs, boss.Stats.Name, (Width - (boss.Stats.Name.Length * 4)) / 2, Height - 20, 0xFF8080F0u);
            Bar(rects, (Width - 200) / 2, Height - 12, 200, boss.Health, boss.Stats.Health, 0xFF4040E0u);
        }

        if (world.GoTime > 0f && ((int)(world.GoTime * 3f) & 1) == 0)
        {
            Text(glyphs, "GO >", Width - 60, 116, 0xFF40C8FFu, 3);
        }

        if (session.Banner is { } banner)
        {
            float t = session.BannerTime;
            bool visible = float.IsInfinity(banner.Seconds) || t < banner.Seconds - 0.3f || ((int)(t * 10f) & 1) == 0;

            if (visible)
            {
                int y = 74;
                Text(glyphs, banner.Title, (Width - (banner.Title.Length * 12)) / 2, y, 0xFF40C8FFu, 3);
                Text(glyphs, banner.Subtitle, (Width - (banner.Subtitle.Length * 4)) / 2, y + 22, TextColor);
            }
        }
    }

    /// <summary>A health bar: a dark frame, a dark red back, and the health in <paramref name="color"/>.</summary>
    private void Bar(Span<HudRect> rects, int x, int y, int width, int value, int max, uint color)
    {
        if (_rectCount + 3 > MaxRects)
        {
            return;
        }

        int fill = (int)MathF.Ceiling(width * Math.Clamp(value / (float)max, 0f, 1f));
        rects[_rectCount++] = new HudRect { X = x - 1, Y = y - 1, W = width + 2, H = 7, Color = ShadowColor };
        rects[_rectCount++] = new HudRect { X = x, Y = y, W = width, H = 5, Color = 0xFF201050u };
        rects[_rectCount++] = new HudRect { X = x, Y = y, W = fill, H = 5, Color = color };
    }

    /// <summary>
    /// Adds a line of text, with a drop shadow unless it is a sign; each character advances four
    /// pixels times <paramref name="scale"/>.
    /// </summary>
    private void Text(Span<Glyph> glyphs, string text, int x, int y, uint color, int scale = 1, int flags = 0, bool shadow = true)
    {
        for (int pass = shadow ? 0 : 1; pass < 2; pass++)
        {
            uint c = pass == 0 ? ShadowColor : color;
            int offset = pass == 0 ? scale : 0;

            for (int i = 0; i < text.Length && _glyphCount < MaxGlyphs; i++)
            {
                int index = PixelFont.Index(text[i]);

                if (index != 0)
                {
                    glyphs[_glyphCount++] = new Glyph { X = x + (i * 4 * scale) + offset, Y = y + offset, Index = index, Color = c, Scale = scale, Flags = flags };
                }
            }
        }
    }

    /// <summary>
    /// The renderer's own random numbers for particle spray: drawing from the game's would make the
    /// fight depend on whether it is being watched.
    /// </summary>
    private float NextRandom()
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return (_random & 0xFFFFFF) / 16777216f;
    }

    /// <summary>Writes the session's new bursts into the particle ring buffer, in place.</summary>
    private void SpawnParticles(GameSession session)
    {
        Span<Particle> particles = _particles.AsSpan();

        foreach (ParticleBurst burst in session.Bursts)
        {
            for (int i = 0; i < burst.Count; i++)
            {
                float angle = NextRandom() * MathF.Tau;
                float speed = burst.Speed * (0.3f + (0.7f * NextRandom()));
                Vector2 velocity = new(MathF.Cos(angle) * speed, (MathF.Sin(angle) * speed) - (burst.UpBias * burst.Speed));
                float life = burst.Life * (0.6f + (0.4f * NextRandom()));

                particles[_nextParticle] = new Particle
                {
                    Position = new Float2(burst.Position.X, burst.Position.Y),
                    Velocity = new Float2(velocity.X, velocity.Y),
                    Color = new Float3(burst.Color.X, burst.Color.Y, burst.Color.Z),
                    Life = life,
                    MaxLife = life,
                    Size = burst.Size,
                    Gravity = burst.Gravity,
                    Drag = 1.5f,
                };

                _nextParticle = (_nextParticle + 1) % MaxParticles;
            }
        }
    }
}
