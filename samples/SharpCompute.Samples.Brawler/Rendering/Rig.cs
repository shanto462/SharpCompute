// Original SharpCompute sample (MIT).
using System;
using System.Numerics;
using SharpCompute.Samples.Brawler.Game;

namespace SharpCompute.Samples.Brawler.Rendering;

/// <summary>How a kind of fighter looks: its colors (0xRRGGBB), its build and its head.</summary>
public sealed record Look(uint Skin, uint Top, uint Sleeve, uint Pants, uint Boots, uint Hair, uint Accent, float Bulk, HeadStyle Head)
{
    public static Look For(FighterKind kind) => kind switch
    {
        // Riva: teal jacket, red bandana, yellow hand wraps.
        FighterKind.Player => new(0xE2A982, 0x2FA89A, 0x2FA89A, 0x2C3552, 0x5A3A28, 0x2A1A14, 0xE04848, 1f, HeadStyle.Bandana),
        // Deckhands: yellow rain slickers, navy beanies.
        FighterKind.Grunt => new(0xC89070, 0xD8B030, 0xD8B030, 0x3A3F48, 0x222226, 0x304C8C, 0x304C8C, 1f, HeadStyle.Beanie),
        // Hooks: a purple vest over bare arms, a cyan headband, a steel hook.
        FighterKind.Dasher => new(0xB07858, 0x7A3C9A, 0xB07858, 0x282830, 0x1C1C22, 0xB07858, 0x40D0E0, 0.9f, HeadStyle.Headband),
        // Bulk: a green vest, a beard, enormous.
        FighterKind.Brute => new(0xA06848, 0x3E6B3A, 0xA06848, 0x4A3A30, 0x2A2220, 0xA06848, 0x2A1A10, 1.35f, HeadStyle.Beard),
        // The harbormaster: a navy greatcoat, a captain's cap, a grey beard, an anchor on a chain.
        _ => new(0xD0A080, 0x1E2E5A, 0x1E2E5A, 0x1A2240, 0x141414, 0xE8E8E0, 0xB4B4B4, 1.3f, HeadStyle.Captain),
    };
}

public enum HeadStyle
{
    Bandana,
    Beanie,
    Headband,
    Beard,
    Captain,
}

/// <summary>
/// Builds a fighter's segments from its <see cref="Pose"/> and <see cref="Look"/>: forward
/// kinematics for the legs, torso, head and arms, then the facing, the rotation of a fall, and the
/// fighter's place on screen. The parts are layered far arm, far leg, torso, near leg, head, near
/// arm, weapon, so the near limbs pass in front of the body.
/// </summary>
public static class Rig
{
    public const int MaxSegments = 28;

    private const float LayerFarArm = 0f;
    private const float LayerFarLeg = 1f;
    private const float LayerTorso = 2f;
    private const float LayerNearLeg = 3f;
    private const float LayerHead = 4f;
    private const float LayerFace = 5f;
    private const float LayerNearArm = 6f;
    private const float LayerWeapon = 7f;

    /// <summary>
    /// Writes <paramref name="f"/>'s segments into <paramref name="segments"/> from
    /// <paramref name="first"/> and returns the puppet that draws them; the camera is at
    /// <paramref name="cameraX"/>. <paramref name="depth"/> is the fighter's place in the depth order.
    /// </summary>
    public static Puppet Build(Fighter f, Pose pose, float time, int cameraX, float depth, Span<Segment> segments, int first)
    {
        Look look = Look.For(f.Kind);
        float s = f.Stats.Scale * Tuning.BodyScale;
        float bulk = look.Bulk;
        Span<Segment> parts = segments.Slice(first, MaxSegments);
        int n = 0;

        // Bone lengths at scale 1: about 58 pixels from boots to crown.
        float thigh = 13f * s, shin = 13f * s, torso = 18f * s, upper = 11f * s, fore = 10f * s, head = 5.5f * s;
        Vector2 hip = new(pose.HipX * s, (-(thigh + shin) * 0.97f) + (pose.HipY * s));

        // Legs.
        (Vector2 nearKnee, Vector2 nearAnkle, Vector2 nearToe) = Leg(hip, pose.NearThigh, pose.NearKnee, thigh, shin, s);
        (Vector2 farKnee, Vector2 farAnkle, Vector2 farToe) = Leg(hip + new Vector2(-1.5f * s, 0f), pose.FarThigh, pose.FarKnee, thigh, shin, s);

        // Torso, neck, head.
        Vector2 up = new(MathF.Sin(pose.Lean), -MathF.Cos(pose.Lean));
        Vector2 neck = hip + (up * torso);
        Vector2 headUp = new(MathF.Sin(pose.Lean + pose.Head), -MathF.Cos(pose.Lean + pose.Head));
        Vector2 headCenter = neck + (headUp * (head + (1.5f * s)));
        Vector2 headForward = new(-headUp.Y, headUp.X);
        Vector2 shoulder = neck + (up * (-2f * s));

        // Arms.
        (Vector2 nearElbow, Vector2 nearHand) = Arm(shoulder, pose.NearShoulder, pose.NearElbow, upper, fore);
        (Vector2 farElbow, Vector2 farHand) = Arm(shoulder + new Vector2(-1.5f * s, 0f), pose.FarShoulder, pose.FarElbow, upper, fore);

        uint skin = look.Skin, top = look.Top, sleeve = look.Sleeve, pants = look.Pants, boots = look.Boots;
        uint fist = f.Kind == FighterKind.Player ? 0xF0D060u : skin;
        float limb = s * bulk;

        // Far arm, far leg (darker: they are on the shadow side).
        Add(parts, ref n, shoulder + new Vector2(-1.5f * s, 0f), farElbow, 3.1f * limb, 2.7f * limb, Dark(sleeve), LayerFarArm);
        Add(parts, ref n, farElbow, farHand, 2.7f * limb, 2.3f * limb, Dark(sleeve == top ? sleeve : skin), LayerFarArm);
        Add(parts, ref n, farHand, farHand, 3.0f * limb, 3.0f * limb, Dark(fist), LayerFarArm);
        Add(parts, ref n, hip + new Vector2(-1.5f * s, 0f), farKnee, 4.2f * limb, 3.5f * limb, Dark(pants), LayerFarLeg);
        Add(parts, ref n, farKnee, farAnkle, 3.5f * limb, 2.8f * limb, Dark(pants), LayerFarLeg);
        Add(parts, ref n, farAnkle, farToe, 3.0f * s, 2.6f * s, Dark(boots), LayerFarLeg);

        // Torso: hips, chest, and a coat's skirt for the harbormaster.
        Add(parts, ref n, hip, neck + (up * (-4f * s)), 5.8f * limb, 7.2f * limb, top, LayerTorso);
        Add(parts, ref n, hip + new Vector2(-2f * s, 1f * s), hip + new Vector2(2f * s, 1f * s), 5.2f * limb, 5.2f * limb, pants, LayerTorso);

        if (f.Kind == FighterKind.Boss)
        {
            Vector2 skirt = hip + (Rotate(up, MathF.PI) * (12f * s));
            Add(parts, ref n, hip + (up * (2f * s)), skirt, 6.5f * limb, 8f * limb, top, LayerTorso);
        }

        Add(parts, ref n, hip + (up * (1f * s)), hip + (up * (1f * s)) + new Vector2(0.5f, 0f), 1.2f * s, 1.2f * s, look.Accent == 0x2A1A10u ? 0x8A7A50u : 0xC8B070u, LayerTorso + 0.5f, detail: true);

        // Near leg.
        Add(parts, ref n, hip, nearKnee, 4.2f * limb, 3.5f * limb, pants, LayerNearLeg);
        Add(parts, ref n, nearKnee, nearAnkle, 3.5f * limb, 2.8f * limb, pants, LayerNearLeg);
        Add(parts, ref n, nearAnkle, nearToe, 3.0f * s, 2.6f * s, boots, LayerNearLeg);

        // Neck and head.
        Add(parts, ref n, neck + (up * (-1f * s)), headCenter, 2.4f * limb, 2.4f * limb, skin, LayerHead);
        Add(parts, ref n, headCenter, headCenter, head, head, skin, LayerHead);
        n = HeadDress(parts, n, look, f, headCenter, headUp, headForward, head, s, time);

        // The eye: a dot toward the front of the face.
        Vector2 eye = headCenter + (headForward * (2.6f * s)) + (headUp * (0.6f * s));
        Add(parts, ref n, eye, eye, 0.9f * s, 0.9f * s, 0x141018u, LayerFace + 0.5f, detail: true);

        // Near arm.
        Add(parts, ref n, shoulder, nearElbow, 3.1f * limb, 2.7f * limb, sleeve, LayerNearArm);
        Add(parts, ref n, nearElbow, nearHand, 2.7f * limb, 2.3f * limb, sleeve == top ? sleeve : skin, LayerNearArm);
        Add(parts, ref n, nearHand, nearHand, 3.0f * limb, 3.0f * limb, fist, LayerNearArm);

        // What the near hand holds.
        Vector2 forearm = Vector2.Normalize(nearHand - nearElbow + new Vector2(0.001f, 0f));
        n = Weapon(parts, n, f, nearHand, forearm, s);

        // A fall tips the body back about the hip; lying down, it rests on the pier.
        if (pose.Rotation != 0f)
        {
            float lowest = float.MinValue;

            for (int i = 0; i < n; i++)
            {
                parts[i].A = ToFloat2(RotateAbout(ToVector(parts[i].A), hip, -pose.Rotation));
                parts[i].B = ToFloat2(RotateAbout(ToVector(parts[i].B), hip, -pose.Rotation));
                lowest = MathF.Max(lowest, MathF.Max(parts[i].A.Y + parts[i].RadiusA, parts[i].B.Y + parts[i].RadiusB));
            }

            if (pose.Grounded)
            {
                for (int i = 0; i < n; i++)
                {
                    parts[i].A.Y -= lowest;
                    parts[i].B.Y -= lowest;
                }
            }
        }

        // Facing (the spin flips it every few frames), then onto the screen.
        int facing = f.Facing;

        if (f.State == FighterState.Attack && f.Attack is { Move: Move.Spin } && ((int)(f.StateTime / 0.07f) & 1) == 1)
        {
            facing = -facing;
        }

        float ox = f.X - cameraX;
        float oy = f.Z - f.H;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;

        for (int i = 0; i < n; i++)
        {
            ref Segment seg = ref parts[i];
            seg.A = new Float2(ox + (seg.A.X * facing), oy + seg.A.Y);
            seg.B = new Float2(ox + (seg.B.X * facing), oy + seg.B.Y);
            float r = MathF.Max(seg.RadiusA, seg.RadiusB) + 2f;
            minX = MathF.Min(minX, MathF.Min(seg.A.X, seg.B.X) - r);
            maxX = MathF.Max(maxX, MathF.Max(seg.A.X, seg.B.X) + r);
            minY = MathF.Min(minY, MathF.Min(seg.A.Y, seg.B.Y) - r);
            maxY = MathF.Max(maxY, MathF.Max(seg.A.Y, seg.B.Y) + r);
        }

        float shadow = f.State is FighterState.Down or FighterState.Defeated ? 26f * s : 13f * s * MathF.Max(0.4f, 1f - (f.H / 120f));

        return new Puppet
        {
            MinX = (int)MathF.Floor(minX),
            MinY = (int)MathF.Floor(minY),
            MaxX = (int)MathF.Ceiling(maxX),
            MaxY = (int)MathF.Ceiling(maxY),
            First = first,
            Count = n,
            Depth = depth,
            GroundY = f.Z,
            Flash = f.FlashTime > 0f ? 0.85f : 0f,
            ShadowX = ox + (f.State is FighterState.Down or FighterState.Defeated ? -10f * s * facing : 0f),
            ShadowRadius = shadow,
            Reflect = 1f,
        };
    }

    private static (Vector2 Knee, Vector2 Ankle, Vector2 Toe) Leg(Vector2 hip, float thighAngle, float kneeBend, float thigh, float shin, float s)
    {
        Vector2 knee = hip + (new Vector2(MathF.Sin(thighAngle), MathF.Cos(thighAngle)) * thigh);
        float shinAngle = thighAngle - kneeBend;
        Vector2 ankle = knee + (new Vector2(MathF.Sin(shinAngle), MathF.Cos(shinAngle)) * shin);
        float footAngle = shinAngle * 0.5f;
        Vector2 toe = ankle + (new Vector2(MathF.Cos(footAngle), -MathF.Sin(footAngle)) * (4.5f * s));
        return (knee, ankle, toe);
    }

    private static (Vector2 Elbow, Vector2 Hand) Arm(Vector2 shoulder, float shoulderAngle, float elbowBend, float upper, float fore)
    {
        Vector2 elbow = shoulder + (new Vector2(MathF.Sin(shoulderAngle), MathF.Cos(shoulderAngle)) * upper);
        float forearm = shoulderAngle + elbowBend;
        Vector2 hand = elbow + (new Vector2(MathF.Sin(forearm), MathF.Cos(forearm)) * fore);
        return (elbow, hand);
    }

    /// <summary>Hair, hats and beards.</summary>
    private static int HeadDress(Span<Segment> parts, int n, Look look, Fighter f, Vector2 c, Vector2 up, Vector2 forward, float r, float s, float time)
    {
        switch (look.Head)
        {
            case HeadStyle.Bandana:
                // Dark hair under a red bandana whose tails flap behind.
                Add(parts, ref n, c + (up * (1.5f * s)) - (forward * (1f * s)), c + (up * (1.5f * s)) + (forward * (1.5f * s)), r * 0.9f, r * 0.85f, look.Hair, LayerHead + 0.2f);
                Add(parts, ref n, c + (up * (2.5f * s)) - (forward * (2f * s)), c + (up * (2.5f * s)) + (forward * (2.5f * s)), r * 0.62f, r * 0.55f, look.Accent, LayerHead + 0.4f);
                float flap = MathF.Sin((time * 14f) + f.Id) * 1.5f * s;
                Vector2 knot = c + (up * (1.5f * s)) - (forward * (5f * s));
                Add(parts, ref n, knot, knot - (forward * (5f * s)) + (up * flap) - (up * (2f * s)), 1.4f * s, 0.9f * s, look.Accent, LayerHead + 0.3f);
                break;

            case HeadStyle.Beanie:
                Add(parts, ref n, c + (up * (2f * s)) - (forward * (1f * s)), c + (up * (2f * s)) + (forward * (1.5f * s)), r * 0.88f, r * 0.85f, look.Hair, LayerHead + 0.3f);
                Add(parts, ref n, c + (up * (0.6f * s)) - (forward * (4f * s)), c + (up * (0.6f * s)) + (forward * (3.5f * s)), 1.5f * s, 1.5f * s, Dark(look.Hair), LayerHead + 0.4f);
                break;

            case HeadStyle.Headband:
                Add(parts, ref n, c + (up * (1.8f * s)) - (forward * (4.5f * s)), c + (up * (1.8f * s)) + (forward * (4.5f * s)), 1.3f * s, 1.3f * s, look.Accent, LayerHead + 0.3f);
                break;

            case HeadStyle.Beard:
                Add(parts, ref n, c - (up * (2.5f * s)) + (forward * (1.5f * s)), c - (up * (3.5f * s)) + (forward * (0.5f * s)), 2.8f * s, 2.4f * s, look.Accent, LayerHead + 0.3f);
                break;

            case HeadStyle.Captain:
                Add(parts, ref n, c - (up * (2.5f * s)) + (forward * (1.5f * s)), c - (up * (3.5f * s)) + (forward * (0.5f * s)), 2.6f * s, 2.2f * s, look.Accent, LayerHead + 0.3f);
                Add(parts, ref n, c + (up * (3.2f * s)) - (forward * (2f * s)), c + (up * (3.6f * s)) + (forward * (1.5f * s)), r * 0.7f, r * 0.75f, look.Hair, LayerHead + 0.4f);
                Add(parts, ref n, c + (up * (2f * s)) - (forward * (1f * s)), c + (up * (2f * s)) + (forward * (6f * s)), 1.1f * s, 1.1f * s, 0x101010u, LayerHead + 0.5f);
                Add(parts, ref n, c + (up * (3.2f * s)), c + (up * (3.2f * s)), 1.1f * s, 1.1f * s, 0xE8C040u, LayerHead + 0.6f, detail: true);
                break;
        }

        return n;
    }

    /// <summary>The pipe, the hook or the anchor in the near hand.</summary>
    private static int Weapon(Span<Segment> parts, int n, Fighter f, Vector2 hand, Vector2 forearm, float s)
    {
        if (f.Kind == FighterKind.Player && f.WeaponUses > 0)
        {
            Add(parts, ref n, hand - (forearm * (5f * s)), hand + (forearm * (22f * s)), 1.7f * s, 1.6f * s, 0x9AA0AAu, LayerWeapon);
        }
        else if (f.Kind == FighterKind.Dasher)
        {
            Vector2 bend = new(-forearm.Y, forearm.X);
            Vector2 tip = hand + (forearm * (7f * s));
            Add(parts, ref n, hand, tip, 1.2f * s, 1.0f * s, 0xC8D0D8u, LayerWeapon);
            Add(parts, ref n, tip, tip + (bend * (3.5f * s)) - (forearm * (2f * s)), 1.0f * s, 0.7f * s, 0xC8D0D8u, LayerWeapon);
        }
        else if (f.Kind == FighterKind.Boss)
        {
            // The chain pays out to its full length while the sweep can hit.
            bool sweeping = f.State == FighterState.Attack && f.Attack is { Move: Move.BossSweep } a && f.StateTime >= a.Startup && f.StateTime < a.Startup + a.Active + 0.12f;
            Vector2 direction = sweeping ? forearm : new Vector2(0.25f, 1f);
            Vector2 anchor = hand + (Vector2.Normalize(direction) * ((sweeping ? 40f : 14f) * s));
            Add(parts, ref n, hand, anchor, 0.9f * s, 0.9f * s, 0x8890A0u, LayerWeapon);
            Vector2 along = Vector2.Normalize(direction);
            Vector2 across = new(-along.Y, along.X);
            Add(parts, ref n, anchor - (along * (2f * s)), anchor + (along * (7f * s)), 1.6f * s, 1.8f * s, 0x50586Au, LayerWeapon);
            Add(parts, ref n, anchor + (along * (7f * s)) - (across * (5f * s)), anchor + (along * (7f * s)) + (across * (5f * s)), 1.5f * s, 1.5f * s, 0x50586Au, LayerWeapon);
        }

        return n;
    }

    private static void Add(Span<Segment> parts, ref int n, Vector2 a, Vector2 b, float ra, float rb, uint rgb, float layer, bool detail = false)
    {
        if (n < parts.Length)
        {
            parts[n++] = new Segment
            {
                A = ToFloat2(a),
                B = ToFloat2(b),
                RadiusA = ra,
                RadiusB = rb,
                Color = Pack(rgb),
                Layer = layer,
                Flags = detail ? 1 : 0,
            };
        }
    }

    /// <summary>0xRRGGBB as an RGBA8 pixel with red in the low byte.</summary>
    public static uint Pack(uint rgb) => ((rgb >> 16) & 0xFFu) | (rgb & 0xFF00u) | ((rgb & 0xFFu) << 16) | 0xFF000000u;

    /// <summary>The same color a little darker, for the far limbs.</summary>
    private static uint Dark(uint rgb)
    {
        uint r = ((rgb >> 16) & 0xFFu) * 7 / 10, g = ((rgb >> 8) & 0xFFu) * 7 / 10, b = (rgb & 0xFFu) * 7 / 10;
        return (r << 16) | (g << 8) | b;
    }

    private static Vector2 Rotate(Vector2 v, float angle) =>
        new((v.X * MathF.Cos(angle)) - (v.Y * MathF.Sin(angle)), (v.X * MathF.Sin(angle)) + (v.Y * MathF.Cos(angle)));

    private static Vector2 RotateAbout(Vector2 p, Vector2 pivot, float angle) => pivot + Rotate(p - pivot, angle);

    private static Float2 ToFloat2(Vector2 v) => new(v.X, v.Y);

    private static Vector2 ToVector(Float2 v) => new(v.X, v.Y);
}
