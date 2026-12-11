using System;
using System.Linq;
using SharpCompute.Samples.Audio;
using SharpCompute.Samples.Brawler;
using SharpCompute.Samples.Brawler.Game;
using SharpCompute.Samples.Brawler.Rendering;

namespace SharpCompute.Tests.Brawler;

/// <summary>Breakwater on the GPU: the puppets, the depth order, the reflections, the HUD, the upscale, and the sound.</summary>
public sealed class BreakwaterRenderTests
{
    [Fact]
    public void ArtFontAndRig_Build()
    {
        uint[] atlas = Art.BuildAtlas();

        Assert.Equal(Art.Width * Art.Height, atlas.Length);
        Assert.Contains(atlas, static p => p >> 24 == 128u);   // glowing pixels (the coins)
        Assert.Contains(atlas, static p => p >> 24 == 255u);   // lit pixels
        Assert.Equal(64, PixelFont.Masks.Length);

        // Every kind of fighter, in every state, builds within its segment budget and a sane box.
        Segment[] segments = new Segment[Rig.MaxSegments];

        foreach (FighterKind kind in Enum.GetValues<FighterKind>())
        {
            foreach (Move move in Enum.GetValues<Move>().Where(static m => m != Move.None))
            {
                Fighter f = new(1, kind, 240f, 220f);
                f.StartAttack(move);
                f.StateTime = AttackSpec.For(move).Startup + 0.01f;
                Puppet q = Rig.Build(f, Poses.For(f, 1f), 1f, 0, 0f, segments, 0);

                Assert.InRange(q.Count, 18, Rig.MaxSegments);
                Assert.InRange(q.MaxY - q.MinY, 20, 170);
                Assert.InRange(q.MaxX - q.MinX, 10, 200);
            }
        }
    }

    [Fact]
    public void ALyingFighter_RestsOnThePier()
    {
        Fighter f = new(1, FighterKind.Grunt, 240f, 220f);
        f.Enter(FighterState.Down);
        Segment[] segments = new Segment[Rig.MaxSegments];
        Puppet q = Rig.Build(f, Poses.For(f, 0f), 0f, 0, 0f, segments, 0);

        // Lying flat: wide and low, its lowest point on the ground line.
        Assert.True(q.MaxX - q.MinX > 2 * (q.MaxY - q.MinY), $"{q.MaxX - q.MinX} wide, {q.MaxY - q.MinY} tall");
        Assert.InRange(q.MaxY, 220, 224);
    }

    [MetalFact]
    public void TheScene_IsOpaque_AndDrawsThePlayerInHerJacket()
    {
        using Renderer renderer = new(GraphicsDevice.GetDefault());
        GameSession session = Started();
        Fighter p = session.World.Player;
        renderer.Render(session, Tuning.StepSeconds);

        ReadOnlySpan<uint> frame = renderer.PackedFrame;
        Assert.All(frame.ToArray(), static c => Assert.Equal(0xFFu, c >> 24));
        Assert.Equal(1, renderer.PuppetCount);

        // The chest, a third of the way up from the feet: the teal jacket, green above red.
        uint chest = frame[((int)(p.Z - 44f) * Renderer.Width) + (int)p.X];
        Assert.True(G(chest) > R(chest) + 20, $"chest pixel {chest:X8}");
    }

    [MetalFact]
    public void TheNearerFighter_IsDrawnInFront()
    {
        using Renderer renderer = new(GraphicsDevice.GetDefault());
        GameSession session = Started();
        World world = session.World;
        Fighter p = world.Player;

        // A deckhand (yellow slicker) just behind the player, then just in front of her.
        Fighter grunt = world.Spawn(FighterKind.Grunt, p.X, p.Z - 4f);
        grunt.Facing = p.Facing;
        renderer.Render(session, 0f);
        uint behind = renderer.PackedFrame[((int)(p.Z - 44f) * Renderer.Width) + (int)p.X];

        grunt.Z = p.Z + 4f;
        renderer.Render(session, 0f);
        uint front = renderer.PackedFrame[((int)(p.Z - 44f) * Renderer.Width) + (int)p.X];

        Assert.True(G(behind) > R(behind), $"the player's teal in front: {behind:X8}");
        Assert.True(R(front) > B(front) + 40, $"the deckhand's yellow in front: {front:X8}");
    }

    [MetalFact]
    public void TheWetPier_ReflectsTheFighterBelowHerFeet()
    {
        using Renderer renderer = new(GraphicsDevice.GetDefault());
        GameSession session = Started();
        Fighter p = session.World.Player;
        int x = (int)p.X, y = (int)p.Z + 30;

        renderer.Render(session, 0f);
        uint with = renderer.PackedFrame[(y * Renderer.Width) + x];

        p.Z = Tuning.DepthMax;
        p.X += 200f;
        renderer.Render(session, 0f);
        uint without = renderer.PackedFrame[(y * Renderer.Width) + x];

        Assert.NotEqual(with, without);
    }

    [MetalFact]
    public void TheHud_DrawsThePlayersHealth()
    {
        using Renderer renderer = new(GraphicsDevice.GetDefault());
        GameSession session = new();
        session.World.Player.Health = 50;
        session.Step(InputState.None);
        renderer.Render(session, 0f);

        // The bar starts at (8, 14) and is 100 wide: full color up to 50, the dark back after.
        ReadOnlySpan<uint> frame = renderer.PackedFrame;
        uint full = frame[(16 * Renderer.Width) + 30];
        uint empty = frame[(16 * Renderer.Width) + 90];
        Assert.True(R(full) > 200 && G(full) > 180, $"health {full:X8}");
        Assert.True(R(empty) < 100 && G(empty) < 60, $"lost health {empty:X8}");
    }

    [MetalFact]
    public void Upscale_WritesExactWholePixelBlocks_WithBlackBorders()
    {
        GraphicsDevice device = GraphicsDevice.GetDefault();
        using Renderer renderer = new(device);
        GameSession session = new();
        session.Step(InputState.None);

        // 1000 × 600: scale 2 (960 × 540), centered with 20- and 30-pixel borders.
        using ReadWriteTexture2D<Rgba32> target = device.AllocateReadWriteTexture2D<Rgba32>(1000, 600);
        renderer.Render(session, Tuning.StepSeconds, target);

        Rgba32[] window = target.ToArray();
        ReadOnlySpan<uint> frame = renderer.PackedFrame;
        Assert.Equal(new Rgba32(0, 0, 0, 255), window[(10 * 1000) + 10]);

        foreach ((int sx, int sy) in new[] { (0, 0), (100, 50), (479, 269), (240, 200) })
        {
            uint expected = frame[(sy * Renderer.Width) + sx];

            for (int dy = 0; dy < 2; dy++)
            {
                for (int dx = 0; dx < 2; dx++)
                {
                    Rgba32 c = window[((30 + (sy * 2) + dy) * 1000) + 20 + (sx * 2) + dx];
                    Assert.Equal(expected & 0xFFFFFFu, c.R | ((uint)c.G << 8) | ((uint)c.B << 16));
                }
            }
        }
    }

    [MetalFact]
    public void TheSameGame_RendersTheSameFrames()
    {
        static uint[] Play()
        {
            using Renderer renderer = new(GraphicsDevice.GetDefault());
            GameSession session = new();
            Pilot pilot = new();

            for (int i = 0; i < 120 * 20; i++)
            {
                session.Step(pilot.Next(session.World));

                if (i % 2 == 1)
                {
                    renderer.Render(session, 2 * Tuning.StepSeconds);
                    session.TakeEffects();
                }
            }

            return renderer.PackedFrame.ToArray();
        }

        Assert.Equal(Play(), Play());
    }

    [MetalFact]
    public void Effects_AndTheme_RenderAsAudibleClips()
    {
        using ChipSynth synth = new(GraphicsDevice.GetDefault());

        foreach ((GameEvent e, ToneSpec tone) in GameAudio.Effects)
        {
            using AudioClip clip = synth.Render(tone);
            Assert.True(clip.Samples.ToArray().Max(MathF.Abs) > 0.05f, $"{e} is silent.");
        }

        using AudioClip theme = synth.Render(GameAudio.Theme());
        Assert.Equal(32 * 60.0 / 132.0, theme.Duration, 0.01);
        Assert.True(theme.Samples.ToArray().Max(MathF.Abs) <= 1f);

        using AudioClip finale = synth.Render(GameAudio.Finale());
        Assert.True(finale.Duration > 5);
    }

    [MetalFact]
    public void Audio_IsASilentNoOp_WhenMuted()
    {
        using GameAudio audio = new(GraphicsDevice.GetDefault(), mute: true);
        audio.Play([new GameEventAt(GameEvent.Hit, default)], 0, finished: false);
        audio.Muted = true;
        Assert.False(audio.Muted);
    }

    /// <summary>A new game, half a second in: past the fade from black.</summary>
    private static GameSession Started()
    {
        GameSession session = new();

        for (int i = 0; i < 60; i++)
        {
            session.Step(InputState.None);
        }

        return session;
    }

    private static int R(uint c) => (int)(c & 0xFF);

    private static int G(uint c) => (int)((c >> 8) & 0xFF);

    private static int B(uint c) => (int)((c >> 16) & 0xFF);
}
