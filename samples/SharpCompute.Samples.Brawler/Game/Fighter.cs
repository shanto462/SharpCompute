// Original SharpCompute sample (MIT).
using System.Collections.Generic;

namespace SharpCompute.Samples.Brawler.Game;

/// <summary>What a fighter is doing.</summary>
public enum FighterState
{
    Idle,
    Walk,
    Attack,
    Jump,
    Hurt,

    /// <summary>Knocked off its feet and flying.</summary>
    Airborne,

    /// <summary>Lying on the pier after a knockdown.</summary>
    Down,
    GetUp,
    Grabbing,
    Grabbed,
    Throwing,

    /// <summary>Thrown by the player: flies, hits whoever it lands among, and lands hard.</summary>
    Thrown,

    /// <summary>Out of the fight: blinks, then leaves (an enemy) or waits (the player, at game over).</summary>
    Defeated,
    Victory,
}

/// <summary>
/// A fighter, the player or an enemy. <see cref="X"/> runs along the pier, <see cref="Z"/> is the
/// screen y of the ground under its feet (its depth) and <see cref="H"/> its height above that
/// ground. All in pixels; plain data that <see cref="World"/> moves.
/// </summary>
public sealed class Fighter
{
    public Fighter(int id, FighterKind kind, float x, float z)
    {
        Id = id;
        Kind = kind;
        Stats = KindStats.For(kind);
        Health = Stats.Health;
        X = x;
        Z = z;
    }

    public int Id { get; }

    public FighterKind Kind { get; }

    public KindStats Stats { get; }

    public float X { get; set; }

    public float Z { get; set; }

    public float H { get; set; }

    public float VX { get; set; }

    public float VZ { get; set; }

    public float VH { get; set; }

    /// <summary>+1 facing right, −1 facing left.</summary>
    public int Facing { get; set; } = 1;

    public int Health { get; set; }

    public FighterState State { get; private set; }

    /// <summary>Seconds in the current state.</summary>
    public float StateTime { get; set; }

    /// <summary>The attack being made, while <see cref="State"/> is <see cref="FighterState.Attack"/>.</summary>
    public AttackSpec? Attack { get; private set; }

    /// <summary>Who the current attack (or throw) has already hit: each target once.</summary>
    public List<int> HitIds { get; } = [];

    /// <summary>How long a light hit stuns, for <see cref="FighterState.Hurt"/>.</summary>
    public float Stun { get; set; }

    public int ComboStep { get; set; }

    public float SinceAttack { get; set; } = 99f;

    /// <summary>An attack pressed during the last one, made as soon as it ends.</summary>
    public bool BufferedAttack { get; set; }

    public float Invulnerable { get; set; }

    /// <summary>Seconds of white flash left, after being hit.</summary>
    public float FlashTime { get; set; }

    /// <summary>Distance walked, which drives the walk cycle.</summary>
    public float Walked { get; set; }

    /// <summary>Swings left in the pipe the fighter holds; 0 without one.</summary>
    public int WeaponUses { get; set; }

    /// <summary>The other half of a grab.</summary>
    public Fighter? Partner { get; set; }

    public int Knees { get; set; }

    /// <summary>Seconds left of the knee animation while grabbing.</summary>
    public float KneeTime { get; set; }

    /// <summary>The fighter that threw this one: its throw hits others and scores for it.</summary>
    public Fighter? ThrownBy { get; set; }

    // The enemy's brain (EnemyBrain): attack cooldown, when it next reconsiders, which side of the
    // player it keeps to, how far it hangs back when it isn't one of the attackers.
    public float Cooldown { get; set; }

    public float Think { get; set; }

    public int Side { get; set; } = 1;

    public float HoldDistance { get; set; } = 80f;

    public float HoldDepth { get; set; }

    public bool Engaged { get; set; }

    /// <summary>True once an enemy has walked onto the screen; from then on it stays on it.</summary>
    public bool Entered { get; set; }

    /// <summary>The boss calls for help once, at half health.</summary>
    public bool CalledHelp { get; set; }

    /// <summary>Gone from the fight (an enemy after <see cref="FighterState.Defeated"/>).</summary>
    public bool Removed { get; set; }

    public bool IsPlayer => Kind == FighterKind.Player;

    public bool Airborne => H > 0f || VH > 0f;

    /// <summary>Free to walk, jump or start an attack.</summary>
    public bool CanAct => State is FighterState.Idle or FighterState.Walk;

    /// <summary>Can be hit right now.</summary>
    public bool Vulnerable =>
        !Removed && Invulnerable <= 0f &&
        State is not (FighterState.Down or FighterState.GetUp or FighterState.Defeated or FighterState.Thrown or FighterState.Airborne or FighterState.Victory);

    /// <summary>True while the current attack can hit.</summary>
    public bool AttackActive =>
        State == FighterState.Attack && Attack is { } a && StateTime >= a.Startup &&
        (a.Move == Move.JumpKick ? Airborne : StateTime < a.Startup + a.Active);

    /// <summary>Changes state; the state's clock starts again.</summary>
    public void Enter(FighterState state)
    {
        if (State == FighterState.Attack && state != FighterState.Attack)
        {
            Attack = null;
        }

        State = state;
        StateTime = 0f;
    }

    public void StartAttack(Move move)
    {
        Attack = AttackSpec.For(move);
        HitIds.Clear();
        State = FighterState.Attack;
        StateTime = 0f;
        BufferedAttack = false;
    }

    public override string ToString() => $"{Stats.Name}#{Id} {State} at ({X:F0}, {Z:F0}) hp {Health}";
}

/// <summary>A crate or barrel on the pier: two blows break it and it drops what is inside.</summary>
public sealed class Prop(int id, PropKind kind, float x, float z, ItemKind contents)
{
    public int Id { get; } = id;

    public PropKind Kind { get; } = kind;

    public float X { get; } = x;

    public float Z { get; } = z;

    public ItemKind Contents { get; } = contents;

    public int Health { get; set; } = 2;

    public bool Broken => Health <= 0;

    public float FlashTime { get; set; }
}

public enum PropKind
{
    Crate,
    Barrel,
}

/// <summary>Something to pick up: walk over it.</summary>
public enum ItemKind
{
    /// <summary>A grilled fish: heals.</summary>
    Fish,

    /// <summary>A pouch of coins: points.</summary>
    Coins,

    /// <summary>A length of pipe: longer, harder swings for a while.</summary>
    Pipe,
}

public sealed class Item(ItemKind kind, float x, float z)
{
    public ItemKind Kind { get; } = kind;

    public float X { get; set; } = x;

    public float Z { get; } = z;

    public float H { get; set; }

    public float VH { get; set; }

    public float Age { get; set; }

    public bool Taken { get; set; }
}
