using System;
using UnityEngine;

[Serializable]
public struct LocomotionMovementConfig
{
    public float MaxSpeed;
    public float Acceleration;
    public float Deceleration;
    [Tooltip("Velocity steering strength while moving (1/s). Higher values align velocity with input sooner. Zero disables steering assistance. Independent of facing rotation and no-input braking.")]
    public float DirectionResponse;
    public float RotateSpeed;
    public float TurnResponseTime;

    public static LocomotionMovementConfig Default => new LocomotionMovementConfig
    {
        MaxSpeed = 5f,
        Acceleration = 20f,
        Deceleration = 32f,
        DirectionResponse = 12f,
        RotateSpeed = 600f,
        TurnResponseTime = 0.08f,
    };

    public bool IsValid => IsFiniteNonNegative(MaxSpeed)
        && IsFiniteNonNegative(Acceleration) && IsFiniteNonNegative(Deceleration)
        && IsFiniteNonNegative(DirectionResponse)
        && IsFiniteNonNegative(RotateSpeed) && IsFiniteNonNegative(TurnResponseTime);

    public LocomotionMovementConfig Sanitize()
    {
        // Preserve the existing API, but never substitute unrelated default movement rules.
        if (!IsValid)
            throw new ArgumentException("Locomotion movement configuration is invalid.");
        return this;
    }

    private static bool IsFiniteNonNegative(float value) =>
        !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;
}

[Serializable]
public struct LocomotionStrafeConfig
{
    public float MaxSpeed;
    public float Acceleration;
    public float Deceleration;

    public static LocomotionStrafeConfig Default => new LocomotionStrafeConfig
    { MaxSpeed = 3.5f, Acceleration = 20f, Deceleration = 20f };

    public bool IsValid => LocomotionDataValidation.IsFiniteNonNegative(MaxSpeed)
        && LocomotionDataValidation.IsFiniteNonNegative(Acceleration)
        && LocomotionDataValidation.IsFiniteNonNegative(Deceleration);

    public LocomotionMovementConfig ApplyTo(in LocomotionMovementConfig ground)
    {
        if (!IsValid) throw new ArgumentException("Strafe movement configuration is invalid.");
        var result = ground.Sanitize();
        result.MaxSpeed = MaxSpeed;
        result.Acceleration = Acceleration;
        result.Deceleration = Deceleration;
        return result.Sanitize();
    }
}

[Serializable]
public struct LocomotionAirConfig
{
    public float SpeedScale;
    public float ControlScale;

    public static LocomotionAirConfig Default => new LocomotionAirConfig
    { SpeedScale = 0.7f, ControlScale = 0.3f };

    public bool IsValid => LocomotionDataValidation.IsFiniteNonNegative(SpeedScale)
        && LocomotionDataValidation.IsFiniteNonNegative(ControlScale);

    public LocomotionMovementConfig ApplyTo(in LocomotionMovementConfig ground)
    {
        if (!IsValid) throw new ArgumentException("Air movement configuration is invalid.");
        var result = ground.Sanitize();
        result.MaxSpeed *= SpeedScale;
        result.Acceleration *= ControlScale;
        result.Deceleration *= ControlScale;
        result.DirectionResponse *= ControlScale;
        result.RotateSpeed *= ControlScale;
        return result.Sanitize();
    }
}

internal static class LocomotionDataValidation
{
    internal static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    internal static bool IsFinite(Vector2 value) => IsFinite(value.x) && IsFinite(value.y);
    internal static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    internal static bool IsFiniteNonNegative(float value) => IsFinite(value) && value >= 0f;
    internal static bool IsValidPlanarDirection(Vector3 direction) =>
        IsFinite(direction.x) && IsFinite(direction.z)
        && direction.x * direction.x + direction.z * direction.z > 0.0001f;
}
