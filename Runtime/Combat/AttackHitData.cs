using System;
using CombatSample.Tags;
using UnityEngine;

public struct AttackHitData
{
    public float Damage { get; }
    public ActorVitals Attacker { get; }
    public GameObject Target { get; }  // Fixed: target object that was hit
    public Collider TargetCollider { get; } // 本帧命中的具体碰撞体（用于VFX锚点）
    public Vector3 HitPoint { get; }
    public Tag HitEventTag { get; }

    public AttackHitData(float damage, ActorVitals attacker, GameObject target, Collider targetCollider, Vector3 hitPoint, Tag hitEventTag = null)
    {
        Damage = damage;
        Attacker = attacker;
        Target = target;
        TargetCollider = targetCollider;
        HitPoint = hitPoint;
        HitEventTag = hitEventTag;
    }
}

public enum HitResolveOutcome
{
    None = 0,
    Normal = 1,
    AlreadyDead = 2,
}

public readonly struct HitResolveResult
{
    public HitResolveOutcome Outcome { get; }
    public bool DamageApplied { get; }
    public bool HitReactionApplied { get; }
    public bool ImpactAllowed { get; }
    public bool TargetKilled { get; }

    private HitResolveResult(HitResolveOutcome outcome, bool damageApplied, bool hitReactionApplied, bool impactAllowed, bool targetKilled)
    {
        Outcome = outcome;
        DamageApplied = damageApplied;
        HitReactionApplied = hitReactionApplied;
        ImpactAllowed = impactAllowed;
        TargetKilled = targetKilled;
    }

    public static HitResolveResult Normal(bool hitReactionApplied, bool targetKilled = false)
    {
        return new HitResolveResult(HitResolveOutcome.Normal, true, hitReactionApplied, true, targetKilled);
    }

    public static HitResolveResult AlreadyDead()
    {
        return new HitResolveResult(HitResolveOutcome.AlreadyDead, false, false, false, false);
    }
}

[Serializable]
public class AttackDataConfig
{
    public LayerMask targetLayers = 1 << 8;
    public float _baseDamage = 10f;
    [Tooltip("Optional Event.Combat.Hit.* tag used to resolve the defender's CombatReactionSet.")]
    public TagReference hitEventTag;
}

