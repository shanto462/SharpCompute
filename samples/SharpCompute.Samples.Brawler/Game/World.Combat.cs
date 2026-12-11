// Original SharpCompute sample (MIT).
using System;
using System.Numerics;

namespace SharpCompute.Samples.Brawler.Game;

public sealed partial class World
{
    /// <summary>What a thrown body does to the enemies it lands among.</summary>
    private static readonly AttackSpec s_thrownBody = new(Move.None, 0f, 1f, 0f, -18f, 18f, 10, true, 150f, 160f, 0f, BothSides: true, Heavy: true);

    /// <summary>Every attack in its active window hits whoever stands in its reach, each target once.</summary>
    private void ResolveAttacks()
    {
        for (int i = 0; i < _fighters.Count; i++)
        {
            Fighter f = _fighters[i];

            if (!f.AttackActive)
            {
                continue;
            }

            AttackSpec a = f.Attack!;
            float scale = f.Stats.Scale;

            if (f.IsPlayer)
            {
                for (int j = 1; j < _fighters.Count; j++)
                {
                    Fighter t = _fighters[j];

                    if (!f.HitIds.Contains(t.Id) && InReach(f, a, scale, t.X, t.Z, t.H) && t.Vulnerable)
                    {
                        f.HitIds.Add(t.Id);
                        Hit(f, t, a, a.BothSides ? (t.X >= f.X ? 1 : -1) : f.Facing);
                    }
                }

                foreach (Prop prop in _props)
                {
                    if (!prop.Broken && !f.HitIds.Contains(prop.Id) && InReach(f, a, scale, prop.X, prop.Z, 0f))
                    {
                        f.HitIds.Add(prop.Id);
                        HitProp(prop);
                    }
                }
            }
            else if (!f.HitIds.Contains(Player.Id) && InReach(f, a, scale, Player.X, Player.Z, Player.H) && Player.Vulnerable)
            {
                f.HitIds.Add(Player.Id);
                Hit(f, Player, a, f.Facing);
            }
        }
    }

    private static bool InReach(Fighter f, AttackSpec a, float scale, float x, float z, float h)
    {
        float ahead = a.BothSides ? MathF.Abs(x - f.X) : (x - f.X) * f.Facing;
        float depth = f.Kind == FighterKind.Boss ? Tuning.DepthReach + 3f : Tuning.DepthReach;
        return ahead >= a.ReachMin * scale && ahead <= a.ReachMax * scale &&
               MathF.Abs(z - f.Z) <= depth && MathF.Abs(h - f.H) < 34f;
    }

    /// <summary>A thrown enemy knocks down the other enemies it flies into.</summary>
    private void ResolveThrows()
    {
        for (int i = 1; i < _fighters.Count; i++)
        {
            Fighter body = _fighters[i];

            if (body.State != FighterState.Thrown || body.H > 44f)
            {
                continue;
            }

            for (int j = 1; j < _fighters.Count; j++)
            {
                Fighter t = _fighters[j];

                if (t != body && !body.HitIds.Contains(t.Id) && t.Vulnerable &&
                    MathF.Abs(t.X - body.X) < 18f && MathF.Abs(t.Z - body.Z) <= Tuning.DepthReach)
                {
                    body.HitIds.Add(t.Id);
                    Hit(body.ThrownBy ?? body, t, s_thrownBody, body.VX >= 0f ? 1 : -1);
                }
            }
        }
    }

    /// <summary>
    /// <paramref name="attacker"/>'s <paramref name="attack"/> lands on <paramref name="target"/>,
    /// pushing it toward <paramref name="direction"/>.
    /// </summary>
    public void Hit(Fighter attacker, Fighter target, AttackSpec attack, int direction)
    {
        target.Health = Math.Max(0, target.Health - attack.Damage);
        target.FlashTime = 0.1f;
        _hitStop = attack.Heavy ? Tuning.HitStop * 1.6f : Tuning.HitStop;

        float height = 30f * target.Stats.Scale * Tuning.BodyScale;
        Vector2 contact = new(target.X - (direction * 6f), target.Z - target.H - height);
        Vector3 spark = target.IsPlayer ? new Vector3(1.0f, 0.45f, 0.35f) : new Vector3(1.0f, 0.88f, 0.55f);
        Burst(new ParticleBurst(contact, attack.Heavy ? 22 : 12, spark, attack.Heavy ? 150f : 110f, 0.28f, 1.1f, 200f, 0.2f));
        _flashes.Add(new Flash(contact, spark, attack.Heavy ? 70f : 46f, 0.14f));
        Emit(attack.Heavy ? GameEvent.HeavyHit : GameEvent.Hit, contact);

        if (target.IsPlayer)
        {
            Emit(GameEvent.PlayerHurt, contact);
        }
        else if (attacker.IsPlayer)
        {
            // Being hit puts an enemy off its stroke: a combo that has started can finish.
            target.Cooldown = MathF.Max(target.Cooldown, 0.4f);
            Score += attack.Damage * 10;
            Target = target;
            TargetTime = 2.5f;

            if (attacker.WeaponUses > 0 && attack.Move is Move.Swing1 or Move.Swing2 && --attacker.WeaponUses == 0)
            {
                // The pipe bends and is thrown away.
                Burst(new ParticleBurst(contact, 10, new Vector3(0.7f, 0.75f, 0.85f), 90f, 0.4f, 1.0f, 300f, 0.5f));
            }

            if (attack.Move == Move.Spin)
            {
                // The spinning attack costs a little health for every enemy it hits, but never the last of it.
                attacker.Health = Math.Max(1, attacker.Health - 3);
            }
        }

        // A hit breaks a grab, from either side.
        if (target.State == FighterState.Grabbing)
        {
            Release(target);
        }
        else if (target.State == FighterState.Grabbed && target.Partner != attacker)
        {
            if (target.Partner is { } holder)
            {
                Release(holder);
            }
        }

        if (target.State == FighterState.Grabbed && target.Health > 0)
        {
            // Knees: the enemy is held where it is.
            return;
        }

        if (attack.Knockdown || target.Health <= 0)
        {
            KnockDown(target, direction, attack.Knockback, attack.Lift);
        }
        else if (target.Stats.Armored && target.State == FighterState.Attack)
        {
            // Armored enemies shrug off light blows while they swing.
        }
        else
        {
            target.Stun = attack.Stun * (target.Stats.Armored ? 0.5f : 1f);
            target.VX = direction * attack.Knockback;
            target.Facing = -direction;
            target.Enter(FighterState.Hurt);
        }
    }

    private void KnockDown(Fighter target, int direction, float knockback, float lift)
    {
        if (target.Partner is { } partner)
        {
            Release(target.State == FighterState.Grabbing ? target : partner);
        }

        if (target.IsPlayer)
        {
            target.WeaponUses = 0;
        }

        target.Enter(FighterState.Airborne);
        target.Facing = -direction;
        target.VX = direction * knockback;
        target.VH = MathF.Max(lift, 120f);
        target.H = MathF.Max(target.H, 1f);
        target.Engaged = false;
    }

    private void HitProp(Prop prop)
    {
        prop.Health--;
        prop.FlashTime = 0.1f;
        _hitStop = Tuning.HitStop;
        Vector2 at = new(prop.X, prop.Z - 12f);
        Emit(prop.Broken ? GameEvent.Break : GameEvent.Hit, at);

        if (!prop.Broken)
        {
            return;
        }

        Vector3 wood = prop.Kind == PropKind.Crate ? new Vector3(0.6f, 0.42f, 0.25f) : new Vector3(0.45f, 0.3f, 0.22f);
        Burst(new ParticleBurst(at, 26, wood, 120f, 0.7f, 1.6f, 420f, 0.9f));
        _items.Add(new Item(prop.Contents, prop.X, prop.Z) { H = 8f, VH = 160f });
        Score += 50;
    }
}
