// Original SharpCompute sample (MIT).
namespace SharpCompute.Samples.Brawler.Game;

/// <summary>Who a fighter is.</summary>
public enum FighterKind
{
    Player,
    Grunt,
    Dasher,
    Brute,
    Boss,
}

/// <summary>Every attack in the game, the player's and the enemies'.</summary>
public enum Move
{
    None,
    Jab1,
    Jab2,
    Hook,
    Kick,
    JumpKick,
    Spin,
    Knee,
    Swing1,
    Swing2,
    GruntPunch,
    DasherSlash,
    DasherLunge,
    BruteSwing,
    BossSweep,
    BossCharge,
}

/// <summary>
/// The timing and effect of an attack. It winds up for <see cref="Startup"/> seconds, can hit for
/// <see cref="Active"/> seconds, and recovers for <see cref="Recovery"/>. A target is hit when it
/// stands between <see cref="ReachMin"/> and <see cref="ReachMax"/> pixels in front of the
/// attacker (behind as well when <see cref="BothSides"/>) and within <see cref="Tuning.DepthReach"/>
/// in depth. <see cref="Lunge"/> moves the attacker forward while the attack is active.
/// </summary>
public sealed record AttackSpec(
    Move Move, float Startup, float Active, float Recovery, float ReachMin, float ReachMax, int Damage,
    bool Knockdown, float Knockback, float Lift, float Stun, float Lunge = 0f, bool BothSides = false, bool Heavy = false)
{
    public float Total => Startup + Active + Recovery;

    public static AttackSpec For(Move move) => move switch
    {
        // The player's four-hit chain: two jabs, a hook, a kick that knocks down.
        Move.Jab1 => new(move, 0.05f, 0.06f, 0.12f, 6f, 30f, 6, false, 40f, 0f, 0.36f),
        Move.Jab2 => new(move, 0.05f, 0.06f, 0.12f, 6f, 30f, 6, false, 40f, 0f, 0.36f),
        Move.Hook => new(move, 0.07f, 0.07f, 0.16f, 6f, 32f, 8, false, 60f, 0f, 0.42f),
        Move.Kick => new(move, 0.09f, 0.08f, 0.28f, 6f, 38f, 12, true, 170f, 190f, 0f, Heavy: true),
        Move.JumpKick => new(move, 0.04f, 0.6f, 0.05f, 4f, 36f, 12, true, 160f, 170f, 0f, Heavy: true),
        Move.Spin => new(move, 0.03f, 0.32f, 0.16f, -36f, 36f, 14, true, 190f, 200f, 0f, BothSides: true, Heavy: true),
        Move.Knee => new(move, 0.04f, 0.05f, 0.14f, 0f, 24f, 7, false, 0f, 0f, 0.5f),
        Move.Swing1 => new(move, 0.08f, 0.08f, 0.16f, 6f, 44f, 11, false, 70f, 0f, 0.45f),
        Move.Swing2 => new(move, 0.1f, 0.08f, 0.26f, 6f, 46f, 13, true, 180f, 180f, 0f, Heavy: true),

        // The enemies wind up longer, so the player can see a blow coming.
        Move.GruntPunch => new(move, 0.3f, 0.08f, 0.36f, 6f, 28f, 7, false, 50f, 0f, 0.4f),
        Move.DasherSlash => new(move, 0.22f, 0.08f, 0.3f, 6f, 30f, 8, false, 60f, 0f, 0.4f),
        Move.DasherLunge => new(move, 0.34f, 0.42f, 0.36f, 0f, 22f, 10, true, 150f, 160f, 0f, Lunge: 250f, Heavy: true),
        Move.BruteSwing => new(move, 0.46f, 0.1f, 0.55f, 6f, 38f, 14, true, 190f, 180f, 0f, Heavy: true),
        Move.BossSweep => new(move, 0.5f, 0.14f, 0.6f, -6f, 58f, 13, true, 200f, 190f, 0f, Heavy: true),
        Move.BossCharge => new(move, 0.58f, 0.8f, 0.5f, 0f, 30f, 16, true, 220f, 200f, 0f, Lunge: 270f, Heavy: true),
        _ => new(Move.None, 0f, 0f, 0f, 0f, 0f, 0, false, 0f, 0f, 0f),
    };
}

/// <summary>What a kind of fighter is like.</summary>
public sealed record KindStats(string Name, int Health, float SpeedX, float SpeedZ, float Scale, bool Armored, bool Grabbable, int Score)
{
    public static KindStats For(FighterKind kind) => kind switch
    {
        FighterKind.Player => new("RIVA", 100, 96f, 62f, 1f, false, false, 0),
        FighterKind.Grunt => new("DECKHAND", 34, 52f, 36f, 0.96f, false, true, 200),
        FighterKind.Dasher => new("HOOK", 28, 70f, 46f, 0.98f, false, true, 300),
        FighterKind.Brute => new("BULK", 90, 36f, 26f, 1.22f, true, false, 600),
        _ => new("HARBORMASTER", 240, 48f, 32f, 1.3f, true, false, 5000),
    };
}
