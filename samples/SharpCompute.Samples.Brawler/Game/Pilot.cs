// Original SharpCompute sample (MIT).
using System;

namespace SharpCompute.Samples.Brawler.Game;

/// <summary>
/// Plays the game for the attract mode, the headless frames and the tests: walks right, lines up
/// with the nearest enemy, chains its combo, throws what it grabs, spins when surrounded, steps
/// out of a telegraphed blow, and goes for food when hurt. Deterministic, like the game.
/// </summary>
public sealed class Pilot
{
    private int _steps;
    private float _sinceSpin = 99f;

    public InputState Next(World world)
    {
        _steps++;
        _sinceSpin += Tuning.StepSeconds;
        Fighter p = world.Player;

        if (world.GameOver || world.StageCleared)
        {
            // Starts the next game (GameSession restarts on an attack press).
            return new InputState(false, false, false, false, _steps % 60 == 0, false, false);
        }

        if (p.State == FighterState.Grabbing)
        {
            return new InputState(false, false, false, false, _steps % 12 == 0, false, false);
        }

        Fighter? enemy = NearestEnemy(world);

        if (p.State == FighterState.Attack)
        {
            // Keep the combo going while something is in front.
            return new InputState(false, false, false, false, enemy is not null && enemy.Vulnerable && Lined(p, enemy, 34f) && Ahead(p, enemy) > 0f, false, false);
        }

        if (!p.CanAct)
        {
            return InputState.None;
        }

        if (_sinceSpin > 1.2f && p.Health > 30 && Surrounded(world))
        {
            _sinceSpin = 0f;
            return new InputState(false, false, false, false, false, false, true);
        }

        // Deckhands and hooks are interrupted by a jab, so a blow in their wind-up is answered with one;
        // the armored ones swing through it, so their blows are stepped out of, and the player waits,
        // clear of the line, until the blow is over.
        if (Threat(world) is { } threat && (threat.Stats.Armored || threat.Attack!.Lunge > 0f || !Lined(p, threat, 22f)))
        {
            float clear = threat.Kind == FighterKind.Boss ? 20f : 17f;

            if (MathF.Abs(p.Z - threat.Z) >= clear)
            {
                return InputState.None;
            }

            // Away from the attacker's depth, unless the edge of the pier is in the way.
            int away = p.Z >= threat.Z ? 1 : -1;
            float landing = threat.Z + (away * clear);

            if (landing < Tuning.DepthMin || landing > Tuning.DepthMax)
            {
                away = -away;
            }

            return new InputState(false, false, away < 0, away > 0, false, false, false);
        }

        if (p.Health < 70 && NearestItem(world, ItemKind.Fish) is { } food)
        {
            return Toward(p, food.X, food.Z, 0f);
        }

        if (p.WeaponUses == 0 && NearestItem(world, ItemKind.Pipe) is { } pipe && MathF.Abs(pipe.X - p.X) < 160f)
        {
            return Toward(p, pipe.X, pipe.Z, 0f);
        }

        if (enemy is not null)
        {
            float side = enemy.X >= p.X ? -1f : 1f;
            float reach = p.WeaponUses > 0 ? 30f : 22f;
            float dx = enemy.X - p.X;
            // An armored enemy swings through a combo: draw its swing from the edge of its reach,
            // step out of it, and go in while it recovers.
            if (enemy.Stats.Armored && enemy.Cooldown < 0.5f && enemy.State != FighterState.Hurt)
            {
                float wait = (enemy.Kind == FighterKind.Boss ? 52f : 34f) * enemy.Stats.Scale;
                float spot = enemy.X + (side * wait);

                if (spot < world.CameraLeft + 20f || spot > world.CameraRight - 20f)
                {
                    spot = enemy.X - (side * wait);
                }

                return Toward(p, spot, enemy.Z, 0f);
            }

            if (Lined(p, enemy, reach) && enemy.Vulnerable)
            {
                int face = dx >= 0f ? 1 : -1;

                if (face != p.Facing)
                {
                    return new InputState(face < 0, face > 0, false, false, false, false, false);
                }

                return new InputState(false, false, false, false, _steps % 3 == 0, false, false);
            }

            return Toward(p, enemy.X + (side * reach), enemy.Z, 0f);
        }

        if (world.Items.Count > 0 && NearestItem(world, ItemKind.Coins) is { } coins)
        {
            return Toward(p, coins.X, coins.Z, 0f);
        }

        foreach (Prop prop in world.Props)
        {
            if (!prop.Broken && prop.X > world.CameraLeft + 20f && prop.X < world.CameraRight - 10f)
            {
                float dx = prop.X - p.X;

                if (MathF.Abs(prop.Z - p.Z) <= 4f && dx >= 10f && dx <= 28f)
                {
                    return new InputState(false, p.Facing < 0, false, false, _steps % 4 == 0, false, false);
                }

                return Toward(p, prop.X - 20f, prop.Z, 0f);
            }
        }

        // Nothing to do here: on along the pier, in the middle of it.
        return Toward(p, p.X + 60f, (Tuning.DepthMin + Tuning.DepthMax) / 2f, 0f);
    }

    private static InputState Toward(Fighter p, float x, float z, float tolerance)
    {
        float dx = x - p.X;
        float dz = z - p.Z;
        bool left = dx < -2f - tolerance, right = dx > 2f + tolerance;
        bool up = dz < -2f, down = dz > 2f;
        return new InputState(left, right, up, down, false, false, false);
    }

    private static float Ahead(Fighter p, Fighter e) => (e.X - p.X) * p.Facing;

    private static bool Lined(Fighter p, Fighter e, float reach) =>
        MathF.Abs(e.Z - p.Z) <= 4f && MathF.Abs(e.X - p.X) >= 8f && MathF.Abs(e.X - p.X) <= reach + 6f;

    private static Fighter? NearestEnemy(World world)
    {
        Fighter p = world.Player;
        Fighter? best = null;
        float bestScore = float.MaxValue;

        foreach (Fighter e in world.Fighters)
        {
            if (e.IsPlayer || e.State is FighterState.Defeated || e.Removed || e.X < world.CameraLeft - 10f || e.X > world.CameraRight + 10f)
            {
                continue;
            }

            // Prefer one that is already reeling, then the closest.
            float score = MathF.Abs(e.X - p.X) + (MathF.Abs(e.Z - p.Z) * 1.5f) - (e.State == FighterState.Hurt ? 40f : 0f) + (e.Vulnerable ? 0f : 60f);

            if (score < bestScore)
            {
                bestScore = score;
                best = e;
            }
        }

        return best;
    }

    private static Item? NearestItem(World world, ItemKind kind)
    {
        Item? best = null;
        float bestDistance = float.MaxValue;

        foreach (Item item in world.Items)
        {
            float d = MathF.Abs(item.X - world.Player.X);

            if (item.Kind == kind && item.X > world.CameraLeft && item.X < world.CameraRight && d < bestDistance)
            {
                bestDistance = d;
                best = item;
            }
        }

        return best;
    }

    /// <summary>An enemy winding up a blow that would reach the player.</summary>
    private static Fighter? Threat(World world)
    {
        Fighter p = world.Player;

        foreach (Fighter e in world.Fighters)
        {
            if (!e.IsPlayer && e.State == FighterState.Attack && e.Attack is { } a && e.StateTime < a.Startup + a.Active &&
                MathF.Abs(e.Z - p.Z) <= Tuning.DepthReach + 14f &&
                (e.X - p.X) * -e.Facing >= -4f && MathF.Abs(e.X - p.X) < (a.Lunge > 0f ? (a.Lunge * a.Active) + 60f : (a.ReachMax * e.Stats.Scale) + 10f))
            {
                return e;
            }
        }

        return null;
    }

    private static bool Surrounded(World world)
    {
        Fighter p = world.Player;
        int near = 0;

        foreach (Fighter e in world.Fighters)
        {
            near += !e.IsPlayer && e.Vulnerable && MathF.Abs(e.X - p.X) < 34f && MathF.Abs(e.Z - p.Z) < Tuning.DepthReach ? 1 : 0;
        }

        return near >= 2;
    }
}
