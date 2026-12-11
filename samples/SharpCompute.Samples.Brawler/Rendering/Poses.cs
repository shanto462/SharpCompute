// Original SharpCompute sample (MIT).
using System;
using SharpCompute.Samples.Brawler.Game;

namespace SharpCompute.Samples.Brawler.Rendering;

/// <summary>
/// The joint angles of a fighter, facing right. A limb angle of 0 hangs straight down; a positive
/// thigh or shoulder angle swings it forward (π/2 is level, π straight up), a knee bends the shin
/// back and an elbow folds the forearm forward. <see cref="Rotation"/> tips the whole body back
/// about the hip, for falls; <see cref="Grounded"/> then lowers it onto the pier.
/// </summary>
public struct Pose
{
    public float HipX;
    public float HipY;
    public float Lean;
    public float Head;
    public float NearThigh;
    public float NearKnee;
    public float FarThigh;
    public float FarKnee;
    public float NearShoulder;
    public float NearElbow;
    public float FarShoulder;
    public float FarElbow;
    public float Rotation;
    public bool Grounded;

    public static Pose Lerp(Pose a, Pose b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        // Ease in and out, so blows snap and recover smoothly.
        t = t * t * (3f - (2f * t));
        return new Pose
        {
            HipX = L(a.HipX, b.HipX, t),
            HipY = L(a.HipY, b.HipY, t),
            Lean = L(a.Lean, b.Lean, t),
            Head = L(a.Head, b.Head, t),
            NearThigh = L(a.NearThigh, b.NearThigh, t),
            NearKnee = L(a.NearKnee, b.NearKnee, t),
            FarThigh = L(a.FarThigh, b.FarThigh, t),
            FarKnee = L(a.FarKnee, b.FarKnee, t),
            NearShoulder = L(a.NearShoulder, b.NearShoulder, t),
            NearElbow = L(a.NearElbow, b.NearElbow, t),
            FarShoulder = L(a.FarShoulder, b.FarShoulder, t),
            FarElbow = L(a.FarElbow, b.FarElbow, t),
            Rotation = L(a.Rotation, b.Rotation, t),
            Grounded = t < 0.5f ? a.Grounded : b.Grounded,
        };

        static float L(float x, float y, float t) => x + ((y - x) * t);
    }
}

/// <summary>Picks a fighter's pose from its state, its attack and the time: the whole animation system.</summary>
public static class Poses
{
    /// <summary>The fighting stance, breathing.</summary>
    public static Pose Stance(float time) => new()
    {
        HipY = 1.5f + (MathF.Sin(time * 4f) * 0.5f),
        Lean = 0.1f,
        Head = -0.05f,
        NearThigh = 0.32f,
        NearKnee = 0.3f,
        FarThigh = -0.22f,
        FarKnee = 0.2f,
        NearShoulder = 0.75f,
        NearElbow = 1.9f,
        FarShoulder = 0.5f,
        FarElbow = 2.1f,
    };

    public static Pose For(Fighter f, float time)
    {
        float t = f.StateTime;
        Pose stance = Stance(time + (f.Id * 0.7f));

        switch (f.State)
        {
            case FighterState.Walk:
                return Walk(f.Walked * 0.17f, stance);

            case FighterState.Attack when f.Attack is { } a:
                Pose windup = Windup(a.Move, stance);
                Pose strike = Strike(a.Move, t - a.Startup, stance);

                if (a.Move == Move.JumpKick)
                {
                    return Pose.Lerp(Jump(), strike, t / Math.Max(a.Startup, 0.01f));
                }

                if (t < a.Startup)
                {
                    return Pose.Lerp(stance, windup, t / a.Startup);
                }

                if (t < a.Startup + a.Active)
                {
                    return strike;
                }

                return Pose.Lerp(strike, stance, (t - a.Startup - a.Active) / a.Recovery);

            case FighterState.Jump:
                return Jump();

            case FighterState.Hurt:
                return Pose.Lerp(Hurt(), stance, (t - 0.1f) / Math.Max(f.Stun, 0.2f));

            case FighterState.Airborne:
                Pose flying = Hurt();
                flying.Rotation = Math.Min(1.45f, 0.35f + (t * 3f));
                flying.NearShoulder = 2.4f;
                flying.FarShoulder = 2.1f;
                flying.NearKnee = 0.8f;
                return flying;

            case FighterState.Thrown:
                Pose tumbling = Jump();
                tumbling.Rotation = 0.6f + (t * 11f);
                return tumbling;

            case FighterState.Down or FighterState.Defeated:
                return Lying();

            case FighterState.GetUp:
                Pose crouch = Stance(time);
                crouch.HipY = 9f;
                crouch.NearKnee = 1.6f;
                crouch.FarKnee = 1.4f;
                crouch.NearThigh = 1.0f;
                crouch.Lean = 0.4f;
                crouch.Grounded = true;
                return t < 0.18f ? Pose.Lerp(Lying(), crouch, t / 0.18f) : Pose.Lerp(crouch, stance, (t - 0.18f) / 0.17f);

            case FighterState.Grabbing:
                Pose hold = stance;
                hold.NearShoulder = 1.25f;
                hold.NearElbow = 0.6f;
                hold.FarShoulder = 1.15f;
                hold.FarElbow = 0.7f;
                hold.Lean = 0.12f;

                if (f.KneeTime > 0f)
                {
                    // The knee comes up and goes down again.
                    float k = MathF.Sin((1f - (f.KneeTime / 0.22f)) * MathF.PI);
                    hold.NearThigh = 0.3f + (1.3f * k);
                    hold.NearKnee = 0.3f + (1.9f * k);
                    hold.Lean = 0.12f + (0.15f * k);
                }

                return hold;

            case FighterState.Grabbed:
                return Pose.Lerp(stance, new Pose
                {
                    HipY = 3f, Lean = 0.6f, Head = 0.4f,
                    NearThigh = 0.15f, NearKnee = 0.35f, FarThigh = -0.15f, FarKnee = 0.3f,
                    NearShoulder = 0.35f, NearElbow = 0.2f, FarShoulder = 0.2f, FarElbow = 0.3f,
                }, 1f);

            case FighterState.Throwing:
                Pose heave = stance;
                bool up = t < 0.14f;
                heave.Lean = up ? -0.45f : 0.4f;
                heave.NearShoulder = up ? 2.9f : 1.3f;
                heave.FarShoulder = up ? 2.7f : 1.2f;
                heave.NearElbow = heave.FarElbow = 0.3f;
                return heave;

            case FighterState.Victory:
                Pose cheer = stance;
                cheer.NearShoulder = 3.0f;
                cheer.NearElbow = 0.25f + (0.2f * MathF.Sin(time * 6f));
                cheer.Lean = -0.05f;
                return cheer;

            default:
                return stance;
        }
    }

    private static Pose Walk(float phase, Pose stance)
    {
        float s = MathF.Sin(phase);
        float c = MathF.Cos(phase);
        Pose p = stance;
        p.HipY = 1f - (MathF.Abs(s) * 1.4f);
        p.Lean = 0.12f;
        p.NearThigh = 0.05f + (0.5f * s);
        p.FarThigh = 0.05f - (0.5f * s);
        p.NearKnee = 0.2f + (0.7f * MathF.Max(0f, c));
        p.FarKnee = 0.2f + (0.7f * MathF.Max(0f, -c));
        p.NearShoulder = 0.75f - (0.18f * s);
        p.FarShoulder = 0.5f + (0.18f * s);
        return p;
    }

    private static Pose Jump() => new()
    {
        HipY = 0f, Lean = 0.1f,
        NearThigh = 1.0f, NearKnee = 1.6f, FarThigh = 0.4f, FarKnee = 1.4f,
        NearShoulder = 1.2f, NearElbow = 1.2f, FarShoulder = 0.9f, FarElbow = 1.4f,
    };

    private static Pose Hurt() => new()
    {
        HipY = 2f, Lean = -0.35f, Head = -0.4f,
        NearThigh = 0.2f, NearKnee = 0.4f, FarThigh = -0.3f, FarKnee = 0.3f,
        NearShoulder = 0.6f, NearElbow = 0.4f, FarShoulder = 0.9f, FarElbow = 0.3f,
    };

    private static Pose Lying() => new()
    {
        Rotation = MathF.PI / 2f, Grounded = true, Lean = 0f, Head = 0.1f,
        NearThigh = 0.15f, NearKnee = 0.3f, FarThigh = -0.1f, FarKnee = 0.5f,
        NearShoulder = 2.7f, NearElbow = 0.3f, FarShoulder = 2.4f, FarElbow = 0.5f,
    };

    /// <summary>The pose an attack winds up to: the enemies' wind-ups are big, so they can be read.</summary>
    private static Pose Windup(Move move, Pose stance)
    {
        Pose p = stance;

        switch (move)
        {
            case Move.Kick:
                p.NearThigh = 1.0f; p.NearKnee = 1.8f; p.Lean = -0.1f;
                break;
            case Move.Swing1:
                p.NearShoulder = 2.9f; p.NearElbow = 0.6f; p.Lean = -0.1f;
                break;
            case Move.Swing2:
                p.NearShoulder = -0.6f; p.NearElbow = 0.8f;
                break;
            case Move.Spin:
                p.NearShoulder = 1.57f; p.NearElbow = 0f; p.FarShoulder = -1.57f; p.FarElbow = 0f;
                break;
            case Move.GruntPunch:
                p.NearShoulder = -0.5f; p.NearElbow = 1.6f; p.Lean = -0.12f; p.HipX = -2f;
                break;
            case Move.DasherSlash:
                p.NearShoulder = 2.7f; p.NearElbow = 0.7f; p.Lean = -0.1f;
                break;
            case Move.DasherLunge:
                p.HipY = 6f; p.Lean = 0.45f; p.NearShoulder = -0.4f; p.NearElbow = 1.0f; p.NearThigh = 0.7f; p.NearKnee = 1.2f;
                break;
            case Move.BruteSwing:
                p.NearShoulder = 2.9f; p.NearElbow = 0.4f; p.FarShoulder = 2.7f; p.FarElbow = 0.5f; p.Lean = -0.25f;
                break;
            case Move.BossSweep:
                p.NearShoulder = -1.4f; p.NearElbow = 0.3f; p.Lean = -0.15f; p.HipX = -2f;
                break;
            case Move.BossCharge:
                p.HipY = 4f; p.Lean = -0.2f; p.NearShoulder = 0.3f; p.NearElbow = 1.5f;
                break;
        }

        return p;
    }

    /// <summary>The pose at the moment an attack can hit; <paramref name="t"/> is seconds since then.</summary>
    private static Pose Strike(Move move, float t, Pose stance)
    {
        Pose p = stance;

        switch (move)
        {
            case Move.Jab1:
                p.NearShoulder = 1.62f; p.NearElbow = 0.05f; p.Lean = 0.2f; p.HipX = 2f;
                break;
            case Move.Jab2:
                p.FarShoulder = 1.62f; p.FarElbow = 0.05f; p.NearShoulder = 0.7f; p.NearElbow = 2.1f; p.Lean = 0.25f; p.HipX = 3f;
                break;
            case Move.Hook:
                p.NearShoulder = 1.45f; p.NearElbow = 0.9f; p.Lean = 0.32f; p.HipX = 3f; p.Head = 0.1f;
                break;
            case Move.Kick:
                p.NearThigh = 1.65f; p.NearKnee = 0.05f; p.FarThigh = -0.25f; p.FarKnee = 0.1f; p.Lean = -0.35f; p.HipX = -2f;
                p.NearShoulder = 0.3f; p.NearElbow = 1.2f; p.FarShoulder = -0.6f; p.FarElbow = 1.0f;
                break;
            case Move.JumpKick:
                p.NearThigh = 1.45f; p.NearKnee = 0.05f; p.FarThigh = 0.3f; p.FarKnee = 1.9f; p.Lean = -0.25f;
                p.NearShoulder = 0.2f; p.NearElbow = 1.0f; p.FarShoulder = -0.9f; p.FarElbow = 0.6f;
                break;
            case Move.Spin:
                p.NearShoulder = 1.57f; p.NearElbow = 0f; p.FarShoulder = -1.57f; p.FarElbow = 0f;
                p.NearThigh = 0.6f; p.NearKnee = 1.2f; p.Lean = 0f; p.HipY = -2f;
                break;
            case Move.Swing1:
                p.NearShoulder = 1.35f; p.NearElbow = 0.1f; p.Lean = 0.25f; p.HipX = 2f;
                break;
            case Move.Swing2:
                p.NearShoulder = 1.75f; p.NearElbow = 0f; p.Lean = 0.3f; p.HipX = 3f;
                break;
            case Move.GruntPunch:
                p.NearShoulder = 1.6f; p.NearElbow = 0.1f; p.Lean = 0.28f; p.HipX = 3f;
                break;
            case Move.DasherSlash:
                p.NearShoulder = 0.9f; p.NearElbow = 0.2f; p.Lean = 0.3f; p.HipX = 2f;
                break;
            case Move.DasherLunge:
            case Move.BossCharge:
                // Running at full tilt.
                float run = t * 16f;
                p.Lean = move == Move.BossCharge ? 0.6f : 0.55f;
                p.NearThigh = 0.3f + (0.8f * MathF.Sin(run));
                p.FarThigh = 0.3f - (0.8f * MathF.Sin(run));
                p.NearKnee = 0.4f + (0.8f * MathF.Max(0f, MathF.Cos(run)));
                p.FarKnee = 0.4f + (0.8f * MathF.Max(0f, -MathF.Cos(run)));
                p.NearShoulder = move == Move.BossCharge ? 0.6f : 1.5f;
                p.NearElbow = move == Move.BossCharge ? 1.6f : 0.1f;
                p.FarShoulder = -0.5f;
                break;
            case Move.BruteSwing:
                p.NearShoulder = 1.0f; p.NearElbow = 0.2f; p.FarShoulder = 1.0f; p.FarElbow = 0.3f; p.Lean = 0.45f; p.HipY = 3f;
                break;
            case Move.BossSweep:
                p.NearShoulder = 1.7f; p.NearElbow = 0f; p.Lean = 0.3f; p.HipX = 3f;
                break;
        }

        return p;
    }
}
