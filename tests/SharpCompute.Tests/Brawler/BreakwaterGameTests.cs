using System;
using System.Linq;
using SharpCompute.Samples.Brawler.Game;

namespace SharpCompute.Tests.Brawler;

/// <summary>Breakwater's simulation: plain C#, no GPU, driven step by step.</summary>
public sealed class BreakwaterGameTests
{
    private static readonly InputState Attack = InputState.None with { Attack = true };

    [Fact]
    public void ThePilot_ClearsThePier_WithTheRealGameCode()
    {
        World world = new();
        Pilot pilot = new();
        int steps = 0;

        while (!world.StageCleared && !world.GameOver && steps < 120 * 400)
        {
            world.Step(pilot.Next(world));
            world.ClearEffects();
            steps++;
        }

        Assert.True(world.StageCleared, $"fight {world.EncounterIndex}/{Stage.Encounters.Length} after {steps / 120} s, lives {world.Lives}, game over {world.GameOver}");
        Assert.Equal(Stage.Encounters.Length, world.EncounterIndex);
        Assert.Equal(0, world.EnemiesStanding);
    }

    [Fact]
    public void TheSameInputs_GiveTheSameFight()
    {
        (int Score, float X, float Z, int Health, int Fighters) Play()
        {
            World world = new();
            Pilot pilot = new();

            for (int i = 0; i < 120 * 40; i++)
            {
                world.Step(pilot.Next(world));
                world.ClearEffects();
            }

            return (world.Score, world.Player.X, world.Player.Z, world.Player.Health, world.Fighters.Count);
        }

        Assert.Equal(Play(), Play());
    }

    [Fact]
    public void TheFourHitCombo_KnocksADeckhandDown()
    {
        World world = new();
        Fighter grunt = Facing(world, FighterKind.Grunt);
        int start = grunt.Health;
        bool flew = false;

        for (int i = 0; i < 240 && grunt.State != FighterState.Down; i++)
        {
            world.Step(i % 6 == 0 ? Attack : InputState.None);
            flew |= grunt.State == FighterState.Airborne;
        }

        Assert.True(flew, "the kick lifts it off its feet");
        Assert.Equal(FighterState.Down, grunt.State);
        Assert.Equal(6 + 6 + 8 + 12, start - grunt.Health);
    }

    [Fact]
    public void ThePause_BetweenPresses_StartsTheComboAgain()
    {
        World world = new();
        Fighter p = world.Player;

        world.Step(Attack);
        Assert.Equal(Move.Jab1, p.Attack!.Move);
        Run(world, 0.6f);
        world.Step(Attack);
        Assert.Equal(Move.Jab1, p.Attack!.Move);

        Run(world, 0.25f);
        world.Step(Attack);
        Assert.Equal(Move.Jab2, p.Attack!.Move);
    }

    [Fact]
    public void AGrab_TwoKnees_ThenAThrow_ThatLandsHard()
    {
        World world = new();
        Fighter p = world.Player;
        Fighter grunt = Facing(world, FighterKind.Grunt, distance: 14f);
        grunt.Cooldown = 99f;
        int start = grunt.Health;

        world.Step(InputState.None with { Right = true });
        Assert.Equal(FighterState.Grabbing, p.State);
        Assert.Equal(FighterState.Grabbed, grunt.State);

        for (int i = 0; i < 3; i++)
        {
            world.Step(Attack);
            Run(world, 0.3f);
        }

        Assert.True(grunt.State is FighterState.Thrown or FighterState.Down, $"thrown, not {grunt.State}");
        Run(world, 1f);
        Assert.Equal(FighterState.Down, grunt.State);
        Assert.Equal(7 + 7 + 16, start - grunt.Health);
    }

    [Fact]
    public void AThrownBody_KnocksDownTheEnemyItLandsOn()
    {
        World world = new();
        Fighter held = Facing(world, FighterKind.Grunt, distance: 14f);
        Fighter other = world.Spawn(FighterKind.Grunt, world.Player.X + 90f, world.Player.Z);
        held.Cooldown = other.Cooldown = 99f;

        world.Step(InputState.None with { Right = true });
        world.Step(Attack);
        Run(world, 0.3f);
        world.Step(Attack);
        Run(world, 0.3f);
        world.Step(Attack);

        bool knocked = false;

        for (int i = 0; i < 120; i++)
        {
            world.Step(InputState.None);
            knocked |= other.State is FighterState.Airborne or FighterState.Down;
        }

        Assert.True(knocked, $"the other deckhand is {other.State}");
    }

    [Fact]
    public void ABruiser_SwingsThroughAJab_ButNotThroughAKick()
    {
        World world = new();
        Fighter brute = Facing(world, FighterKind.Brute, distance: 24f);
        brute.StartAttack(Move.BruteSwing);

        world.Step(Attack);
        Run(world, 0.15f);
        Assert.Equal(FighterState.Attack, brute.State);
        Assert.True(brute.Health < brute.Stats.Health, "the jab landed");

        world.Hit(world.Player, brute, AttackSpec.For(Move.Kick), 1);
        Assert.Equal(FighterState.Airborne, brute.State);
    }

    [Fact]
    public void TheSpecial_HitsBothSides_AndCostsHealth_ButNeverTheLastPoint()
    {
        World world = new();
        Fighter p = world.Player;
        Fighter left = world.Spawn(FighterKind.Grunt, p.X - 24f, p.Z);
        Fighter right = world.Spawn(FighterKind.Grunt, p.X + 24f, p.Z);
        p.Health = 4;

        world.Step(InputState.None with { Special = true });
        Run(world, 0.6f);

        Assert.NotEqual(left.Stats.Health, left.Health);
        Assert.NotEqual(right.Stats.Health, right.Health);
        Assert.Equal(1, p.Health);
    }

    [Fact]
    public void AFight_LocksTheScreen_UntilEveryWaveIsBeaten()
    {
        World world = new();
        Fighter p = world.Player;

        while (world.Active is null)
        {
            world.Step(InputState.None with { Right = true });
        }

        float locked = world.CameraLeft;

        for (int i = 0; i < 600; i++)
        {
            world.Step(InputState.None with { Right = true });
        }

        Assert.True(world.Locked);
        Assert.Equal(locked, world.CameraLeft);
        Assert.True(p.X <= world.CameraRight - 14f, "the player is kept on the screen");

        // Beat everyone: the fight ends, the screen unlocks, and the arrow says go.
        for (int i = 0; i < 120 * 20 && world.Active is not null; i++)
        {
            foreach (Fighter e in world.Fighters.Where(f => !f.IsPlayer && f.Health > 0 && f.Vulnerable).ToArray())
            {
                world.Hit(p, e, AttackSpec.For(Move.Kick) with { Damage = 999 }, 1);
            }

            world.Step(InputState.None);
        }

        Assert.Null(world.Active);
        Assert.False(world.Locked);
        Assert.True(world.GoTime > 0f);
        Assert.Equal(1, world.EncounterIndex);
    }

    [Fact]
    public void ACrate_BreaksInTwoBlows_AndTheFishInsideHeals()
    {
        World world = new();
        Fighter p = world.Player;
        Prop crate = world.Props[0];
        Assert.Equal(ItemKind.Fish, crate.Contents);
        world.SetCamera(crate.X - 200f);
        p.X = crate.X - 22f;
        p.Z = crate.Z;
        p.Facing = 1;
        p.Health = 30;

        for (int i = 0; i < 2; i++)
        {
            world.Step(Attack);
            Run(world, 0.5f);
        }

        Assert.True(crate.Broken);
        Assert.Single(world.Items);

        p.X = crate.X;
        Run(world, 0.2f);
        Assert.Empty(world.Items);
        Assert.Equal(70, p.Health);
    }

    [Fact]
    public void LosingAllHealth_CostsALife_AndTheLastOneEndsTheGame()
    {
        World world = new();
        Fighter p = world.Player;
        Fighter grunt = world.Spawn(FighterKind.Grunt, p.X + 30f, p.Z);
        grunt.Cooldown = 99f;

        for (int life = Tuning.StartingLives; life >= 0; life--)
        {
            while (p.State is not (FighterState.Idle or FighterState.Walk) || p.Invulnerable > 0f)
            {
                world.Step(InputState.None);
            }

            world.Hit(grunt, p, AttackSpec.For(Move.BruteSwing) with { Damage = 999 }, -1);
            Run(world, 2f);

            if (life > 0)
            {
                Assert.Equal(life - 1, world.Lives);
                Assert.Equal(p.Stats.Health, p.Health);
                Assert.False(world.GameOver);
            }
        }

        Assert.True(world.GameOver);
        Assert.Contains(world.Events, e => e.Event == GameEvent.GameOver);
    }

    [Fact]
    public void AfterGameOver_AnAttackStartsANewGame()
    {
        GameSession session = new();
        Fighter p = session.World.Player;

        for (int life = Tuning.StartingLives; life >= 0; life--)
        {
            while (p.State is not (FighterState.Idle or FighterState.Walk) || p.Invulnerable > 0f)
            {
                session.Step(InputState.None);
            }

            session.World.Hit(p, p, AttackSpec.For(Move.BruteSwing) with { Damage = 999 }, -1);

            for (int i = 0; i < 480; i++)
            {
                session.Step(InputState.None);
            }
        }

        Assert.True(session.World.GameOver);
        Assert.Equal("GAME OVER", session.Banner?.Title);
        World old = session.World;
        session.Step(Attack);
        Assert.NotSame(old, session.World);
        Assert.False(session.World.GameOver);
    }

    /// <summary>An enemy of <paramref name="kind"/> standing <paramref name="distance"/> in front of the player, facing it.</summary>
    private static Fighter Facing(World world, FighterKind kind, float distance = 22f)
    {
        Fighter p = world.Player;
        p.Facing = 1;
        Fighter e = world.Spawn(kind, p.X + distance, p.Z);
        e.Facing = -1;
        e.Entered = true;
        return e;
    }

    private static void Run(World world, float seconds)
    {
        for (int i = 0; i < (int)(seconds / Tuning.StepSeconds); i++)
        {
            world.Step(InputState.None);
        }
    }
}
