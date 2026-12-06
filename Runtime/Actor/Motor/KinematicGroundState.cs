using UnityEngine;

/// <summary>Contact facts produced by one capsule solve, including carry and ceiling contacts.</summary>
public struct KinematicGroundState
{
    public bool FoundAnyGround;
    public bool IsStableOnGround;
    public Vector3 GroundNormal;
    public Vector3 GroundPoint;
    public Collider GroundCollider;
    public bool HadPlatformCarry;
    public bool HitCeiling;

    /// <summary>An empty contact state with a usable world-up normal.</summary>
    public static KinematicGroundState Airborne => new KinematicGroundState { GroundNormal = Vector3.up };
}
