using System;
using UnityEngine;

/// <summary>Collision and presentation settings for the world-up capsule motor.</summary>
[Serializable]
public struct KinematicMotorSettings
{
    public float skinWidth;
    public float maxSlopeAngle;
    public float maxStepHeight;
    public float minStepDepth;
    public float groundSnapDistance;
    public float airGroundProbeDistance;
    public float ceilingNormalDotThreshold;
    public int maxMoveIterations;
    public int maxDepenetrationIterations;
    public bool pushRigidbodies;
    public float rigidbodyPushSpeed;
    public bool enableMovingPlatforms;
    public bool interpolate;

    /// <summary>Recommended starting values; a zero-initialized struct is not the default preset.</summary>
    public static KinematicMotorSettings Default => new KinematicMotorSettings
    {
        skinWidth = 0.015f,
        maxSlopeAngle = 60f,
        maxStepHeight = 0.5f,
        minStepDepth = 0.05f,
        groundSnapDistance = 0.35f,
        airGroundProbeDistance = 0.02f,
        ceilingNormalDotThreshold = -0.3f,
        maxMoveIterations = 5,
        maxDepenetrationIterations = 4,
        pushRigidbodies = true,
        rigidbodyPushSpeed = 4f,
        enableMovingPlatforms = true,
        interpolate = true,
    };

    /// <summary>Clamps inspector input and replaces non-finite numbers with preset values.</summary>
    public void Sanitize()
    {
        skinWidth = Mathf.Clamp(FiniteOr(skinWidth, 0.015f), 0.0001f, 0.25f);
        maxSlopeAngle = Mathf.Clamp(FiniteOr(maxSlopeAngle, 60f), 0f, 89f);
        maxStepHeight = Mathf.Max(0f, FiniteOr(maxStepHeight, 0.5f));
        minStepDepth = Mathf.Max(0f, FiniteOr(minStepDepth, 0.05f));
        groundSnapDistance = Mathf.Max(0f, FiniteOr(groundSnapDistance, 0.35f));
        airGroundProbeDistance = Mathf.Max(0f, FiniteOr(airGroundProbeDistance, 0.02f));
        ceilingNormalDotThreshold = Mathf.Clamp(FiniteOr(ceilingNormalDotThreshold, -0.3f), -1f, 0f);
        maxMoveIterations = Mathf.Clamp(maxMoveIterations, 1, 32);
        maxDepenetrationIterations = Mathf.Clamp(maxDepenetrationIterations, 1, 32);
        rigidbodyPushSpeed = Mathf.Max(0f, FiniteOr(rigidbodyPushSpeed, 4f));
    }

    internal static float FiniteOr(float value, float fallback)
    {
        return float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
    }
}
