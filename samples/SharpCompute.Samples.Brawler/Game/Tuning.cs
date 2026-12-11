// Original SharpCompute sample (MIT).
using System.Numerics;

namespace SharpCompute.Samples.Brawler.Game;

/// <summary>The fixed numbers of the game: the step, the view, the floor and the stage.</summary>
public static class Tuning
{
    /// <summary>The simulation runs at a fixed 120 Hz, whatever the display does.</summary>
    public const float StepSeconds = 1f / 120f;

    public const int ViewWidth = 480;
    public const int ViewHeight = 270;

    /// <summary>Where the back wall meets the pier, in screen pixels: the floor is everything below.</summary>
    public const int FloorTop = 168;

    /// <summary>The nearest and farthest a fighter's feet can stand (screen y of the ground point).</summary>
    public const float DepthMin = 178f;
    public const float DepthMax = 258f;

    /// <summary>How far apart in depth two fighters can be and still hit each other.</summary>
    public const float DepthReach = 9f;

    public const float Gravity = 900f;
    public const float JumpSpeed = 300f;

    /// <summary>How long every fighter freezes when a blow lands, for weight.</summary>
    public const float HitStop = 0.05f;

    /// <summary>Time between attack presses that still continues a combo.</summary>
    public const float ComboWindow = 0.32f;

    /// <summary>How long a grab holds before the enemy struggles free.</summary>
    public const float GrabSeconds = 1.6f;

    public const int StartingLives = 3;

    /// <summary>How big a fighter of scale 1 is drawn: 1 is about 58 pixels tall, this about 75.</summary>
    public const float BodyScale = 1.3f;

    /// <summary>The width of one back-wall section: warehouse front or open railing.</summary>
    public const int SectionWidth = 320;
}

/// <summary>
/// One step of input. Directions are held; the three buttons are presses, true for the one step
/// after the key went down (the window latches presses so a short tap between two steps counts).
/// </summary>
public readonly record struct InputState(bool Left, bool Right, bool Up, bool Down, bool Attack, bool Jump, bool Special)
{
    public static InputState None => default;

    public int Horizontal => (Right ? 1 : 0) - (Left ? 1 : 0);

    public int Vertical => (Down ? 1 : 0) - (Up ? 1 : 0);
}

/// <summary>What happened in a step, for sound and effects.</summary>
public enum GameEvent
{
    Swing,
    Hit,
    HeavyHit,
    Knockdown,
    Grab,
    Throw,
    Food,
    Coins,
    Weapon,
    Break,
    PlayerHurt,
    Special,
    Go,
    BossAppears,
    StageClear,
    GameOver,
    Thunder,
}

/// <summary>An event and where it happened, in world pixels.</summary>
public readonly record struct GameEventAt(GameEvent Event, Vector2 Position);

/// <summary>A burst of particles to spawn, in world pixels; colors are linear RGB.</summary>
public readonly record struct ParticleBurst(Vector2 Position, int Count, Vector3 Color, float Speed, float Life, float Size, float Gravity, float UpBias);

/// <summary>A line of centered text and how long it stays (infinity: until the session changes it).</summary>
public readonly record struct Banner(string Title, string Subtitle, float Seconds);

/// <summary>A short flash of light where a blow lands, in world pixels.</summary>
public sealed class Flash(Vector2 position, Vector3 color, float radius, float seconds)
{
    public Vector2 Position { get; } = position;

    public Vector3 Color { get; } = color;

    public float Radius { get; } = radius;

    public float Seconds { get; } = seconds;

    public float Age { get; set; }

    /// <summary>1 when new, 0 when gone.</summary>
    public float Strength => 1f - (Age / Seconds);
}
