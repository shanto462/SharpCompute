// Original SharpCompute sample (MIT).
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using SharpCompute.Presentation;
using SharpCompute.Samples.Brawler.Game;
using SharpCompute.Samples.Brawler.Rendering;
using SharpCompute.Samples.Shaders;
using static System.FormattableString;

namespace SharpCompute.Samples.Brawler;

/// <summary>
/// Breakwater: a side-scrolling brawler on a harbor pier at night, in the rain. The game logic is
/// plain C# on the CPU at a fixed 120 Hz; every pixel is computed on the GPU by SharpCompute
/// shaders, the fighters included: each is a jointed puppet of tapered capsules, posed on the CPU
/// and drawn as signed distance fields, one thread per pixel.
/// </summary>
public static class Program
{
    private const string Usage = """
        Breakwater: a SharpCompute brawler

          SharpCompute.Samples.Brawler [--demo] [--mute]
          SharpCompute.Samples.Brawler --headless --frames <dir> [--seconds <s>] [--fps <n>] [--from <s>]
          SharpCompute.Samples.Brawler --check-stage

        Keys: arrows or WASD move (up and down walk into and out of the screen)
              Z or J attack (press again to chain a combo) · X, K or Space jump (attack in the air
              for a flying kick) · C or L special (hits all around, costs a little health)
              walk into a reeling enemy to grab it: attack to knee, attack again to throw, or jump
              to throw it behind you · R restart · M mute · P pause · Esc quit
        --demo         the pilot plays (attract mode)
        --headless     no window: the pilot plays and PNG frames are written to <dir>, two per second
                       (or <n> per second with --fps, e.g. 30 to make a clip); --from plays that many
                       seconds first without writing frames
        --check-stage  no GPU: the pilot plays the whole stage; exits 0 if it clears it
        """;

    // Must stay synchronous: MetalWindow needs the process main thread, which only a synchronous Main keeps.
    public static int Main(string[] args)
    {
        bool demo = false, headless = false, check = false, mute = false;
        string? frames = null;
        double seconds = 8;
        double from = 0;
        int fps = 2;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--demo":
                    demo = true;
                    break;
                case "--mute":
                    mute = true;
                    break;
                case "--headless":
                    headless = true;
                    break;
                case "--frames" when i + 1 < args.Length:
                    frames = args[++i];
                    break;
                case "--seconds" when i + 1 < args.Length && double.TryParse(args[i + 1], CultureInfo.InvariantCulture, out double s) && s > 0:
                    seconds = s;
                    i++;
                    break;
                case "--from" when i + 1 < args.Length && double.TryParse(args[i + 1], CultureInfo.InvariantCulture, out double t) && t >= 0:
                    from = t;
                    i++;
                    break;
                case "--fps" when i + 1 < args.Length && int.TryParse(args[i + 1], CultureInfo.InvariantCulture, out int f) && f is >= 1 and <= 60:
                    fps = f;
                    i++;
                    break;
                case "--check-stage":
                    check = true;
                    break;
                case "-h" or "--help":
                    Console.WriteLine(Usage);
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown or incomplete argument '{args[i]}'.");
                    Console.Error.WriteLine(Usage);
                    return 1;
            }
        }

        if (check)
        {
            return CheckStage();
        }

        if (!GraphicsDevice.IsSupported)
        {
            Console.Error.WriteLine("No Metal device: SharpCompute needs macOS 15+ on Apple Silicon.");
            return 1;
        }

        if (headless)
        {
            return RunHeadless(frames, seconds, fps, from);
        }

        if (!MetalWindow.IsSupported)
        {
            Console.Error.WriteLine("No window server: run Breakwater from a terminal in a desktop session (or use --headless).");
            return 1;
        }

        return RunWindow(demo, mute);
    }

    private static int RunWindow(bool demo, bool mute)
    {
        GraphicsDevice device = GraphicsDevice.GetDefault();
        using Renderer renderer = new(device);
        using GameAudio audio = new(device, mute);
        GameSession session = new();
        Pilot pilot = new();

        using MetalWindow window = new(device, "Breakwater", 960, 540);
        ReadWriteTexture2D<Rgba32> target = device.AllocateReadWriteTexture2D<Rgba32>(window.Width, window.Height);
        double accumulator = 0;
        bool paused = false;

        // The window texture is only reallocated on resize, never per frame.
        window.Resized += (_, _) =>
        {
            target.Dispose();
            target = device.AllocateReadWriteTexture2D<Rgba32>(window.Width, window.Height);
        };

        // A button tapped and released between two polls would never be seen by IsKeyDown: presses
        // are latched from the key events until the next simulation step takes them.
        bool attack = false, jump = false, special = false;

        window.KeyDown += (_, e) =>
        {
            if (e.IsRepeat)
            {
                return;
            }

            switch (e.Key)
            {
                case Key.Z or Key.J:
                    attack = true;
                    break;
                case Key.X or Key.K or Key.Space:
                    jump = true;
                    break;
                case Key.C or Key.L:
                    special = true;
                    break;
                case Key.Escape:
                    window.Close();
                    break;
                case Key.R:
                    session = new GameSession();
                    pilot = new Pilot();
                    break;
                case Key.M:
                    audio.Muted = !audio.Muted;
                    break;
                case Key.P:
                    paused = !paused;
                    break;
            }
        };

        Console.WriteLine(Usage);

        try
        {
            window.Run(frame =>
            {
                // Fixed 120 Hz simulation, independent of the display; input is sampled once per step.
                accumulator = paused ? 0 : accumulator + Math.Min(frame.DeltaTime, 0.1);
                int steps = 0;

                while (accumulator >= Tuning.StepSeconds && steps < 12)
                {
                    InputState input = demo ? pilot.Next(session.World) : ReadInput(window) with { Attack = attack, Jump = jump, Special = special };
                    attack = jump = special = false;
                    session.Step(input);
                    accumulator -= Tuning.StepSeconds;
                    steps++;
                }

                renderer.Render(session, steps * Tuning.StepSeconds, target);
                audio.Play(session.Events, session.World.CameraLeft, session.Finished);
                session.TakeEffects();
                window.Present(target);
            });
        }
        finally
        {
            target.Dispose();
        }

        return 0;
    }

    private static InputState ReadInput(MetalWindow window) => new(
        Left: window.IsKeyDown(Key.Left) || window.IsKeyDown(Key.A),
        Right: window.IsKeyDown(Key.Right) || window.IsKeyDown(Key.D),
        Up: window.IsKeyDown(Key.Up) || window.IsKeyDown(Key.W),
        Down: window.IsKeyDown(Key.Down) || window.IsKeyDown(Key.S),
        Attack: false,
        Jump: false,
        Special: false);

    /// <summary>
    /// No window: the pilot plays <paramref name="from"/> seconds unseen, then <paramref name="seconds"/>
    /// more rendered, and a PNG is written every 1/<paramref name="fps"/> s.
    /// </summary>
    private static int RunHeadless(string? frames, double seconds, int fps, double from)
    {
        GraphicsDevice device = GraphicsDevice.GetDefault();
        using Renderer renderer = new(device);
        GameSession session = new();
        Pilot pilot = new();

        if (frames is not null)
        {
            Directory.CreateDirectory(frames);
        }

        for (int step = 0; step < (int)(from / Tuning.StepSeconds); step++)
        {
            session.Step(pilot.Next(session.World));
            session.TakeEffects();
        }

        int totalSteps = (int)(seconds / Tuning.StepSeconds);
        const int stepsPerFrame = 2;
        int stepsPerImage = Math.Max(stepsPerFrame, (int)Math.Round(1.0 / (fps * Tuning.StepSeconds) / stepsPerFrame) * stepsPerFrame);
        int frameIndex = 0;
        double renderMs = 0;
        int rendered = 0;
        int maxPuppets = 0;

        for (int step = 0; step < totalSteps; step += stepsPerFrame)
        {
            for (int k = 0; k < stepsPerFrame; k++)
            {
                session.Step(pilot.Next(session.World));
            }

            long start = Stopwatch.GetTimestamp();
            renderer.Render(session, stepsPerFrame * Tuning.StepSeconds);
            renderMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            rendered++;
            maxPuppets = Math.Max(maxPuppets, renderer.PuppetCount);
            session.TakeEffects();

            if (frames is not null && step % stepsPerImage == 0)
            {
                string path = Path.Combine(frames, Invariant($"breakwater-{frameIndex++:D4}.png"));
                PngEncoder.Write(path, renderer.FramePixels, Renderer.Width, Renderer.Height);
            }
        }

        World world = session.World;
        Console.WriteLine(Invariant(
            $"{Stage.Name}: {seconds:F1} s simulated, {rendered} frames at {Renderer.Width}×{Renderer.Height}, {renderMs / rendered:F2} ms per frame (wall time), up to {maxPuppets} fighters on screen, fight {world.EncounterIndex}/{Stage.Encounters.Length}, score {world.Score}, {renderer.LiveParticles} particles alive{(frames is null ? "" : $", {frameIndex} PNGs in {Path.GetFullPath(frames)}")}"));
        return 0;
    }

    /// <summary>The pilot plays the whole stage on the CPU: proof that it can be cleared, with the real game code.</summary>
    private static int CheckStage()
    {
        World world = new();
        Pilot pilot = new();
        int steps = 0;
        int fight = -1;

        while (!world.StageCleared && !world.GameOver && steps < 120 * 600)
        {
            world.Step(pilot.Next(world));
            world.ClearEffects();
            steps++;

            if (world.EncounterIndex != fight)
            {
                fight = world.EncounterIndex;
                Console.WriteLine(Invariant($"{steps * Tuning.StepSeconds,6:F1} s  fight {fight}/{Stage.Encounters.Length}  health {world.Player.Health}  lives {world.Lives}  score {world.Score}"));
            }
        }

        string result = world.StageCleared ? "cleared" : world.GameOver ? "GAME OVER" : "NOT cleared in 600 s";
        Console.WriteLine(Invariant($"{Stage.Name} {result} in {steps * Tuning.StepSeconds:F1} s, {world.Lives} lives left, score {world.Score}"));
        return world.StageCleared ? 0 : 2;
    }
}
