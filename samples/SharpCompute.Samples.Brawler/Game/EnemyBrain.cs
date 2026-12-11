// Original SharpCompute sample (MIT).
using System;

namespace SharpCompute.Samples.Brawler.Game;

/// <summary>
/// How the enemies fight. At most two press the player at a time; the rest circle at a distance
/// and wait their turn, so the player is never mobbed from every side at once. Each kind has its
/// own attack: the deckhand punches, the hook slashes and lunges across the screen, the bruiser
/// swings slowly and hard, the harbormaster sweeps an anchor chain and charges.
/// </summary>
internal static class EnemyBrain
{
    private const int MaxAttackers = 2;

    public static void Think(World world, Fighter e, float dt)
    {
        if (e.Removed || !e.CanAct)
        {
            return;
        }

        Fighter p = world.Player;
        float dx = p.X - e.X;
        float dz = p.Z - e.Z;

        if (!e.Entered)
        {
            // Walk onto the screen first.
            e.Facing = e.X < world.CameraLeft + (Tuning.ViewWidth / 2f) ? 1 : -1;
            Walk(e, e.Facing, Math.Sign(e.HoldDepth - e.Z) * 0.5f);
            return;
        }

        if (e.Kind == FighterKind.Boss && !e.CalledHelp && e.Health < e.Stats.Health / 2)
        {
            world.CallHelp(e);
        }

        e.Think -= dt;

        if (e.Think <= 0f)
        {
            e.Think = 0.5f + (world.Random() * 0.7f);
            e.Engaged = e.Engaged || CountEngaged(world) < MaxAttackers;
            e.Side = e.X < p.X ? -1 : 1;
            e.HoldDistance = 70f + (world.Random() * 60f);

            // Now and then an attacker steps back and lets another have a go.
            if (e.Engaged && world.Random() < 0.12f)
            {
                e.Engaged = false;
            }
        }

        bool playerOpen = p.Vulnerable && !world.GameOver;

        if (MathF.Abs(dx) > 2f)
        {
            e.Facing = dx > 0f ? 1 : -1;
        }

        if (playerOpen && e.Cooldown <= 0f && TryAttack(world, e, dx, dz))
        {
            return;
        }

        float reach = 22f * e.Stats.Scale;
        float targetX, targetZ;

        if (e.Engaged && playerOpen)
        {
            targetX = p.X + (e.Side * reach);
            targetZ = p.Z;
        }
        else
        {
            targetX = p.X + (e.Side * e.HoldDistance);
            targetZ = e.HoldDepth;
        }

        // Stay on the screen while waiting.
        targetX = Math.Clamp(targetX, world.CameraLeft + 16f, world.CameraRight - 16f);
        float mx = targetX - e.X;
        float mz = targetZ - e.Z;
        int sx = MathF.Abs(mx) > 3f ? Math.Sign(mx) : 0;
        float sz = MathF.Abs(mz) > 2f ? Math.Sign(mz) : 0f;
        Walk(e, sx, sz);

        if (MathF.Abs(dx) > 2f)
        {
            e.Facing = dx > 0f ? 1 : -1;
        }
    }

    private static bool TryAttack(World world, Fighter e, float dx, float dz)
    {
        float distance = MathF.Abs(dx);
        float scale = e.Stats.Scale;
        bool aligned = MathF.Abs(dz) < Tuning.DepthReach - 2f;

        switch (e.Kind)
        {
            case FighterKind.Dasher when aligned && distance > 70f && distance < 190f && world.Random() < 0.02f:
                Begin(world, e, Move.DasherLunge, 1.6f);
                return true;

            case FighterKind.Boss when MathF.Abs(dz) < 12f && distance > 95f && world.Random() < 0.015f:
                Begin(world, e, Move.BossCharge, 1.5f);
                return true;
        }

        if (!e.Engaged || !aligned)
        {
            return false;
        }

        (Move move, float reach, float cooldown) = e.Kind switch
        {
            FighterKind.Grunt => (Move.GruntPunch, 27f, 1.1f),
            FighterKind.Dasher => (Move.DasherSlash, 29f, 1.0f),
            FighterKind.Brute => (Move.BruteSwing, 36f, 1.5f),
            _ => (Move.BossSweep, 54f, 1.3f),
        };

        if (distance < 6f || distance > reach * scale)
        {
            return false;
        }

        Begin(world, e, move, cooldown);
        return true;
    }

    private static void Begin(World world, Fighter e, Move move, float cooldown)
    {
        e.StartAttack(move);
        e.VX = e.VZ = 0f;
        e.Cooldown = cooldown + (world.Random() * 0.8f);
        world.Emit(GameEvent.Swing, World.Feet(e));
    }

    private static void Walk(Fighter e, float sx, float sz)
    {
        e.VX = sx * e.Stats.SpeedX;
        e.VZ = sz * e.Stats.SpeedZ;
        bool moving = sx != 0f || sz != 0f;

        if (moving != (e.State == FighterState.Walk))
        {
            e.Enter(moving ? FighterState.Walk : FighterState.Idle);
        }
    }

    private static int CountEngaged(World world)
    {
        int n = 0;

        foreach (Fighter f in world.Fighters)
        {
            n += !f.IsPlayer && f.Engaged && f.State != FighterState.Defeated ? 1 : 0;
        }

        return n;
    }
}
