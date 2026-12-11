// Original SharpCompute sample (MIT).
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SharpCompute.Samples.Brawler.Game;

/// <summary>
/// One run through Pier 9: the fighters, the crates and what falls out of them, the camera, the
/// fights that lock the screen, the score and the lives. Plain C# at a fixed step, and
/// deterministic: the same inputs give the same fight, which the pilot, the replay and the tests
/// rely on.
/// </summary>
public sealed partial class World
{
    private readonly List<Fighter> _fighters = [];
    private readonly List<Prop> _props = [];
    private readonly List<Item> _items = [];
    private readonly List<GameEventAt> _events = [];
    private readonly List<ParticleBurst> _bursts = [];
    private readonly List<Flash> _flashes = [];
    private readonly List<(EnemySpawn Spawn, float Wait)> _pending = [];
    private uint _random;
    private int _nextId = 1;
    private int _waveIndex;
    private float _hitStop;

    public World(uint seed = 0x2545F491u)
    {
        _random = seed == 0 ? 1u : seed;
        Player = new Fighter(_nextId++, FighterKind.Player, 120f, 222f);
        _fighters.Add(Player);

        foreach (PropSpawn p in Stage.Props)
        {
            _props.Add(new Prop(1000 + _props.Count, p.Kind, p.X, p.Z, p.Contents));
        }
    }

    public Fighter Player { get; }

    /// <summary>Every fighter still in the fight, the player first.</summary>
    public IReadOnlyList<Fighter> Fighters => _fighters;

    public IReadOnlyList<Prop> Props => _props;

    public IReadOnlyList<Item> Items => _items;

    /// <summary>Events since the last <see cref="ClearEffects"/>.</summary>
    public IReadOnlyList<GameEventAt> Events => _events;

    /// <summary>Particle bursts since the last <see cref="ClearEffects"/>.</summary>
    public IReadOnlyList<ParticleBurst> Bursts => _bursts;

    /// <summary>Light flashes from blows, still glowing.</summary>
    public IReadOnlyList<Flash> Flashes => _flashes;

    /// <summary>The left edge of the view, in world pixels.</summary>
    public float CameraLeft { get; private set; }

    public float CameraRight => CameraLeft + Tuning.ViewWidth;

    /// <summary>True while a fight holds the screen.</summary>
    public bool Locked { get; private set; }

    private float _lockLeft;

    /// <summary>The next fight to start, or <see cref="Stage.Encounters"/>' length when all are done.</summary>
    public int EncounterIndex { get; private set; }

    /// <summary>The fight in progress, if any.</summary>
    public Encounter? Active { get; private set; }

    /// <summary>Seconds left of the "GO" arrow after a fight is won.</summary>
    public float GoTime { get; private set; }

    public int Score { get; private set; }

    /// <summary>Lives left after this one.</summary>
    public int Lives { get; private set; } = Tuning.StartingLives;

    public bool GameOver { get; private set; }

    /// <summary>True once the boss is beaten.</summary>
    public bool StageCleared { get; private set; }

    /// <summary>The enemy the player hit last, whose name and health the HUD shows.</summary>
    public Fighter? Target { get; private set; }

    /// <summary>Seconds left showing <see cref="Target"/>'s health.</summary>
    public float TargetTime { get; private set; }

    /// <summary>Simulated seconds.</summary>
    public float Time { get; private set; }

    /// <summary>Enemies on the pier that can still fight.</summary>
    public int EnemiesStanding
    {
        get
        {
            int n = 0;

            foreach (Fighter f in _fighters)
            {
                n += !f.IsPlayer && !f.Removed && f.State != FighterState.Defeated ? 1 : 0;
            }

            return n;
        }
    }

    /// <summary>A deterministic random number in [0, 1).</summary>
    public float Random()
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return (_random & 0xFFFFFF) / 16777216f;
    }

    /// <summary>Forgets the events and bursts the renderer and the sound have taken.</summary>
    public void ClearEffects()
    {
        _events.Clear();
        _bursts.Clear();
    }

    /// <summary>One fixed step of <see cref="Tuning.StepSeconds"/>.</summary>
    public void Step(InputState input)
    {
        const float dt = Tuning.StepSeconds;
        Time += dt;
        AgeFlashes(dt);

        // A landed blow freezes everyone for a moment.
        if (_hitStop > 0f)
        {
            _hitStop -= dt;
            return;
        }

        if (!GameOver && !StageCleared)
        {
            ControlPlayer(input, dt);
        }
        else if (StageCleared && Player.CanAct && !Player.Airborne)
        {
            Player.VX = Player.VZ = 0f;
            Player.Enter(FighterState.Victory);
        }

        for (int i = 1; i < _fighters.Count; i++)
        {
            EnemyBrain.Think(this, _fighters[i], dt);
        }

        foreach (Fighter f in _fighters)
        {
            Advance(f, dt);
        }

        ResolveAttacks();
        ResolveThrows();
        UpdateItems(dt);
        UpdateEncounters(dt);
        UpdateCamera(dt);

        _fighters.RemoveAll(static f => f.Removed);
        GoTime = MathF.Max(0f, GoTime - dt);
        TargetTime = MathF.Max(0f, TargetTime - dt);

        if (Target is { Removed: true })
        {
            Target = null;
        }
    }

    /// <summary>Puts a fighter of <paramref name="kind"/> on the pier now (for tests and the encounters).</summary>
    public Fighter Spawn(FighterKind kind, float x, float z)
    {
        Fighter f = new(_nextId++, kind, x, z) { Facing = x < Player.X ? 1 : -1 };
        f.HoldDepth = Tuning.DepthMin + (Random() * (Tuning.DepthMax - Tuning.DepthMin));
        f.Think = Random() * 0.5f;
        f.Cooldown = 0.4f + Random();
        _fighters.Add(f);
        return f;
    }

    /// <summary>Moves the camera to <paramref name="left"/> (for tests and the replay).</summary>
    public void SetCamera(float left) => CameraLeft = Math.Clamp(left, 0f, Stage.Length - Tuning.ViewWidth);

    internal void Emit(GameEvent e, Vector2 at) => _events.Add(new GameEventAt(e, at));

    internal void Burst(ParticleBurst burst) => _bursts.Add(burst);

    private void AgeFlashes(float dt)
    {
        foreach (Flash f in _flashes)
        {
            f.Age += dt;
        }

        _flashes.RemoveAll(static f => f.Age >= f.Seconds);
    }

    private void ControlPlayer(InputState input, float dt)
    {
        Fighter p = Player;
        p.SinceAttack += dt;
        p.KneeTime = MathF.Max(0f, p.KneeTime - dt);

        switch (p.State)
        {
            case FighterState.Idle or FighterState.Walk:
                if (input.Special && p.Health > 1)
                {
                    p.StartAttack(Move.Spin);
                    p.Invulnerable = MathF.Max(p.Invulnerable, p.Attack!.Total);
                    p.VX = p.VZ = 0f;
                    Emit(GameEvent.Special, Feet(p));
                    return;
                }

                if (input.Jump)
                {
                    p.VH = Tuning.JumpSpeed;
                    p.VX = input.Horizontal * p.Stats.SpeedX;
                    p.VZ = input.Vertical * p.Stats.SpeedZ * 0.6f;
                    p.Enter(FighterState.Jump);
                    return;
                }

                if (input.Attack || p.BufferedAttack)
                {
                    StartPlayerAttack(p);
                    return;
                }

                p.VX = input.Horizontal * p.Stats.SpeedX;
                p.VZ = input.Vertical * p.Stats.SpeedZ;

                if (input.Horizontal != 0)
                {
                    p.Facing = input.Horizontal;
                }

                bool moving = input.Horizontal != 0 || input.Vertical != 0;

                if (moving != (p.State == FighterState.Walk))
                {
                    p.Enter(moving ? FighterState.Walk : FighterState.Idle);
                }

                if (input.Horizontal != 0 && TryGrab(p))
                {
                    return;
                }

                break;

            case FighterState.Jump:
                if (input.Attack)
                {
                    float vx = p.VX, vz = p.VZ, vh = p.VH;
                    p.StartAttack(Move.JumpKick);
                    (p.VX, p.VZ, p.VH) = (vx, vz, vh);
                    Emit(GameEvent.Swing, Feet(p));
                }

                break;

            case FighterState.Attack:
                if (input.Attack && p.Attack is { Move: not (Move.JumpKick or Move.Spin) })
                {
                    p.BufferedAttack = true;
                }

                break;

            case FighterState.Grabbing:
                GrabbingControl(p, input);
                break;
        }
    }

    private void StartPlayerAttack(Fighter p)
    {
        if (p.SinceAttack > Tuning.ComboWindow)
        {
            p.ComboStep = 0;
        }

        Move move;

        if (p.WeaponUses > 0)
        {
            move = p.ComboStep % 2 == 0 ? Move.Swing1 : Move.Swing2;
            p.ComboStep = (p.ComboStep + 1) % 2;
        }
        else
        {
            move = p.ComboStep switch { 0 => Move.Jab1, 1 => Move.Jab2, 2 => Move.Hook, _ => Move.Kick };
            p.ComboStep = (p.ComboStep + 1) % 4;
        }

        p.StartAttack(move);
        p.VX = p.VZ = 0f;
        p.SinceAttack = 0f;
        Emit(GameEvent.Swing, Feet(p));
    }

    /// <summary>Walking into a stunned or unwary enemy that can be held grabs it.</summary>
    private bool TryGrab(Fighter p)
    {
        foreach (Fighter e in _fighters)
        {
            if (e.IsPlayer || !e.Stats.Grabbable || !e.Vulnerable || e.Airborne ||
                e.State is not (FighterState.Idle or FighterState.Walk or FighterState.Hurt))
            {
                continue;
            }

            float ahead = (e.X - p.X) * p.Facing;

            if (ahead > 0f && ahead < 17f && MathF.Abs(e.Z - p.Z) < 5f)
            {
                p.Enter(FighterState.Grabbing);
                p.VX = p.VZ = 0f;
                p.Partner = e;
                p.Knees = 0;
                e.Enter(FighterState.Grabbed);
                e.Partner = p;
                e.Facing = -p.Facing;
                e.VX = e.VZ = 0f;
                Emit(GameEvent.Grab, Feet(e));
                return true;
            }
        }

        return false;
    }

    private void GrabbingControl(Fighter p, InputState input)
    {
        Fighter? e = p.Partner;

        if (e is null || e.State != FighterState.Grabbed)
        {
            p.Partner = null;
            p.Enter(FighterState.Idle);
            return;
        }

        if (input.Jump || (input.Attack && input.Horizontal == -p.Facing))
        {
            Throw(p, e, -p.Facing);
        }
        else if (input.Attack && p.KneeTime <= 0f)
        {
            if (p.Knees < 2)
            {
                p.Knees++;
                p.KneeTime = 0.22f;
                Hit(p, e, AttackSpec.For(Move.Knee), p.Facing);
            }
            else
            {
                Throw(p, e, p.Facing);
            }
        }
        else if (p.StateTime > Tuning.GrabSeconds)
        {
            // The enemy struggles free and both stagger apart.
            Release(p);
            e.Stun = 0.3f;
            e.Enter(FighterState.Hurt);
            e.VX = p.Facing * 80f;
        }
    }

    private void Throw(Fighter p, Fighter e, int direction)
    {
        p.Partner = null;
        e.Partner = null;
        p.Enter(FighterState.Throwing);
        p.Facing = direction;
        e.ThrownBy = p;
        e.HitIds.Clear();
        e.Enter(FighterState.Thrown);
        e.X = p.X + (direction * 6f);
        e.H = 18f;
        e.VX = direction * 240f;
        e.VH = 210f;
        e.Facing = -direction;
        Emit(GameEvent.Throw, Feet(e));
    }

    private static void Release(Fighter p)
    {
        if (p.Partner is { } e)
        {
            e.Partner = null;

            if (e.State == FighterState.Grabbed)
            {
                e.Enter(FighterState.Idle);
            }
        }

        p.Partner = null;

        if (p.State == FighterState.Grabbing)
        {
            p.Enter(FighterState.Idle);
        }
    }

    /// <summary>Moves a fighter one step and advances its state's clock.</summary>
    private void Advance(Fighter f, float dt)
    {
        f.StateTime += dt;
        f.Invulnerable -= dt;
        f.FlashTime -= dt;
        f.Cooldown -= dt;

        switch (f.State)
        {
            case FighterState.Attack:
                AttackSpec a = f.Attack!;

                if (a.Move == Move.JumpKick)
                {
                    if (Fall(f, dt))
                    {
                        f.VX = f.VZ = 0f;
                        f.Enter(FighterState.Idle);
                    }
                }
                else
                {
                    bool lunging = a.Lunge > 0f && f.StateTime >= a.Startup && f.StateTime < a.Startup + a.Active;
                    f.VX = lunging ? f.Facing * a.Lunge : f.VX * 0.85f;
                    f.VZ = 0f;

                    if (f.StateTime >= a.Total)
                    {
                        f.VX = 0f;
                        f.Enter(FighterState.Idle);
                    }
                }

                break;

            case FighterState.Jump:
                if (Fall(f, dt))
                {
                    f.VX = f.VZ = 0f;
                    f.Enter(FighterState.Idle);
                }

                break;

            case FighterState.Hurt:
                f.VX *= 0.88f;
                f.VZ = 0f;
                Fall(f, dt);

                if (f.StateTime >= f.Stun)
                {
                    f.VX = 0f;
                    f.Enter(FighterState.Idle);
                }

                break;

            case FighterState.Airborne or FighterState.Thrown:
                f.VZ = 0f;

                if (Fall(f, dt))
                {
                    Land(f);
                }

                break;

            case FighterState.Down:
                f.VX = 0f;

                if (f.StateTime >= (f.IsPlayer ? 0.7f : 0.8f))
                {
                    if (f.Health > 0)
                    {
                        f.Enter(FighterState.GetUp);
                    }
                    else
                    {
                        Defeat(f);
                    }
                }

                break;

            case FighterState.GetUp:
                if (f.StateTime >= 0.35f)
                {
                    f.Enter(FighterState.Idle);
                    f.Invulnerable = f.IsPlayer ? 0.7f : 0.15f;
                }

                break;

            case FighterState.Grabbing:
                f.VX = f.VZ = 0f;
                break;

            case FighterState.Grabbed:
                f.VX = f.VZ = 0f;

                if (f.Partner is { State: FighterState.Grabbing } holder)
                {
                    f.X = holder.X + (holder.Facing * 15f);
                    f.Z = holder.Z + 0.5f;
                }
                else
                {
                    f.Partner = null;
                    f.Enter(FighterState.Idle);
                }

                break;

            case FighterState.Throwing:
                if (f.StateTime >= 0.32f)
                {
                    f.Enter(FighterState.Idle);
                }

                break;

            case FighterState.Defeated:
                f.VX = f.VZ = 0f;

                if (!f.IsPlayer && f.StateTime >= 1.1f)
                {
                    f.Removed = true;
                }

                break;

            case FighterState.Victory:
                f.VX = f.VZ = 0f;
                break;
        }

        if (f.State is FighterState.Walk or FighterState.Idle)
        {
            f.Walked += MathF.Sqrt((f.VX * f.VX) + (f.VZ * f.VZ)) * dt;
        }

        f.X += f.VX * dt;
        f.Z = Math.Clamp(f.Z + (f.VZ * dt), Tuning.DepthMin, Tuning.DepthMax);

        if (f.IsPlayer || f.Entered)
        {
            float margin = f.IsPlayer ? 14f : 6f;
            f.X = Math.Clamp(f.X, CameraLeft + margin, CameraRight - margin);
        }
        else if (f.X > CameraLeft + 12f && f.X < CameraRight - 12f)
        {
            f.Entered = true;
        }
    }

    /// <summary>Gravity on a fighter in the air; true on the step it lands.</summary>
    private static bool Fall(Fighter f, float dt)
    {
        if (!f.Airborne)
        {
            return false;
        }

        f.VH -= Tuning.Gravity * dt;
        f.H += f.VH * dt;

        if (f.H <= 0f)
        {
            f.H = 0f;
            f.VH = 0f;
            return true;
        }

        return false;
    }

    private void Land(Fighter f)
    {
        if (f.State == FighterState.Thrown)
        {
            // A throw ends with the landing: the hardest part.
            f.Health -= 16;
            f.FlashTime = 0.12f;
            _hitStop = Tuning.HitStop;

            if (f.ThrownBy is { IsPlayer: true })
            {
                Score += 160;
            }
        }

        f.VX = 0f;
        f.Enter(FighterState.Down);
        Vector2 at = Feet(f);
        Emit(GameEvent.Knockdown, at);
        Burst(new ParticleBurst(at, 16, new Vector3(0.55f, 0.75f, 1.0f), 70f, 0.5f, 1.2f, 260f, 0.9f));
    }

    private void Defeat(Fighter f)
    {
        f.Enter(FighterState.Defeated);

        if (!f.IsPlayer)
        {
            Score += f.Stats.Score;
            return;
        }

        if (Lives > 0)
        {
            Lives--;
            Respawn(f);
        }
        else
        {
            GameOver = true;
            Emit(GameEvent.GameOver, Feet(f));
        }
    }

    /// <summary>The player drops back in with full health, and the landing knocks back whoever is close.</summary>
    private void Respawn(Fighter p)
    {
        p.Health = p.Stats.Health;
        p.WeaponUses = 0;
        p.H = 150f;
        p.VH = 0f;
        p.VX = p.VZ = 0f;
        p.Invulnerable = 3f;
        p.Enter(FighterState.Jump);

        foreach (Fighter e in _fighters)
        {
            if (!e.IsPlayer && e.Vulnerable && MathF.Abs(e.X - p.X) < 90f)
            {
                KnockDown(e, e.X < p.X ? -1 : 1, 150f, 160f);
            }
        }
    }

    private void UpdateItems(float dt)
    {
        Fighter p = Player;

        foreach (Item item in _items)
        {
            item.Age += dt;

            if (item.H > 0f || item.VH > 0f)
            {
                item.VH -= Tuning.Gravity * dt;
                item.H = MathF.Max(0f, item.H + (item.VH * dt));
                item.VH = item.H <= 0f ? 0f : item.VH;
                continue;
            }

            if (!p.CanAct || MathF.Abs(item.X - p.X) > 14f || MathF.Abs(item.Z - p.Z) > 9f)
            {
                continue;
            }

            item.Taken = true;
            Vector2 at = new(item.X, item.Z - 6f);

            switch (item.Kind)
            {
                case ItemKind.Fish:
                    p.Health = Math.Min(p.Stats.Health, p.Health + 40);
                    Score += 100;
                    Emit(GameEvent.Food, at);
                    Burst(new ParticleBurst(at, 14, new Vector3(0.5f, 1.0f, 0.55f), 50f, 0.6f, 1.0f, -40f, 0.6f));
                    break;
                case ItemKind.Coins:
                    Score += 1000;
                    Emit(GameEvent.Coins, at);
                    Burst(new ParticleBurst(at, 18, new Vector3(1.0f, 0.85f, 0.3f), 70f, 0.6f, 1.0f, 120f, 0.8f));
                    break;
                default:
                    p.WeaponUses = 12;
                    p.ComboStep = 0;
                    Emit(GameEvent.Weapon, at);
                    Burst(new ParticleBurst(at, 10, new Vector3(0.75f, 0.85f, 1.0f), 50f, 0.4f, 1.0f, 0f, 0.3f));
                    break;
            }
        }

        _items.RemoveAll(static i => i.Taken);
    }

    private void UpdateEncounters(float dt)
    {
        if (Active is null)
        {
            if (EncounterIndex < Stage.Encounters.Length && Player.X >= Stage.Encounters[EncounterIndex].Trigger && !GameOver)
            {
                Active = Stage.Encounters[EncounterIndex];
                Locked = true;
                _lockLeft = Active.Boss ? Stage.Length - Tuning.ViewWidth : Math.Min(CameraLeft, Stage.Length - Tuning.ViewWidth);
                _waveIndex = 0;
                QueueWave(Active.Waves[0]);
                GoTime = 0f;

                if (Active.Boss)
                {
                    Emit(GameEvent.BossAppears, new Vector2(CameraRight, 220f));
                }
            }

            return;
        }

        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            (EnemySpawn spawn, float wait) = _pending[i];
            wait -= dt;

            if (wait > 0f)
            {
                _pending[i] = (spawn, wait);
                continue;
            }

            _pending.RemoveAt(i);
            float x = spawn.Side < 0 ? _lockLeft - 30f : _lockLeft + Tuning.ViewWidth + 30f;
            Spawn(spawn.Kind, x, spawn.Depth);
        }

        if (_pending.Count > 0 || EnemiesStanding > 0)
        {
            return;
        }

        if (++_waveIndex < Active.Waves.Length)
        {
            QueueWave(Active.Waves[_waveIndex]);
            return;
        }

        bool boss = Active.Boss;
        Active = null;
        Locked = false;
        EncounterIndex++;

        if (boss)
        {
            StageCleared = true;
            Emit(GameEvent.StageClear, Feet(Player));
        }
        else
        {
            GoTime = 3f;
            Emit(GameEvent.Go, new Vector2(CameraRight, 200f));
        }
    }

    private void QueueWave(EnemySpawn[] wave)
    {
        foreach (EnemySpawn s in wave)
        {
            _pending.Add((s, s.Delay));
        }
    }

    /// <summary>The boss calls for help at half health: two deckhands, one from each side.</summary>
    internal void CallHelp(Fighter boss)
    {
        boss.CalledHelp = true;
        Spawn(FighterKind.Grunt, CameraLeft - 30f, 200f);
        Spawn(FighterKind.Grunt, CameraRight + 30f, 246f);
    }

    private void UpdateCamera(float dt)
    {
        float target;

        if (Locked)
        {
            target = _lockLeft;
        }
        else
        {
            // Never back: the pier behind is done with.
            target = Math.Max(CameraLeft, Math.Clamp(Player.X - (Tuning.ViewWidth * 0.42f), 0f, Stage.Length - Tuning.ViewWidth));
        }

        float step = Math.Clamp(target - CameraLeft, -180f * dt, 180f * dt);
        CameraLeft = MathF.Abs(target - CameraLeft) < 0.5f ? target : CameraLeft + (Locked ? step : (target - CameraLeft) * Math.Min(1f, dt * 8f));
    }

    internal static Vector2 Feet(Fighter f) => new(f.X, f.Z);
}
