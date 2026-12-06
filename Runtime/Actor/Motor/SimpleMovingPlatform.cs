using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Translation-only platform, explicitly stepped by the simulation owner before actor motors.
/// It has no FixedUpdate: rendering interpolation never changes the stored simulation endpoints.
/// </summary>
[DisallowMultipleComponent]
public class SimpleMovingPlatform : MonoBehaviour
{
    private static readonly List<SimpleMovingPlatform> Platforms = new List<SimpleMovingPlatform>(16);
    private static readonly IReadOnlyList<SimpleMovingPlatform> PlatformView = Platforms.AsReadOnly();

    public bool autoMove;
    public Vector3 localMoveOffset = new Vector3(0f, 0f, 3f);
    public float moveSpeed = 1f;

    private Rigidbody _body;
    private Vector3 _origin;
    private Quaternion _initialRotation;
    private Vector3 _targetPosition;
    private bool _hasTarget;
    private float _travel;

    /// <summary>Active platforms; use indexed iteration in the fixed simulation loop.</summary>
    public static IReadOnlyList<SimpleMovingPlatform> RegisteredPlatforms => PlatformView;

    /// <summary>World position at the beginning of the latest fixed tick.</summary>
    public Vector3 InitialTickPosition { get; private set; }

    /// <summary>Authoritative world position at the end of the latest fixed tick.</summary>
    public Vector3 TransientPosition { get; private set; }

    /// <summary>Latest fixed displacement, independent of the displayed interpolated pose.</summary>
    public Vector3 FrameDelta { get; private set; }

    /// <summary>Registers a platform once; OnEnable normally owns registration.</summary>
    public static void Register(SimpleMovingPlatform platform)
    {
        if (platform != null && !Platforms.Contains(platform))
            Platforms.Add(platform);
    }

    /// <summary>Removes a platform; OnDisable normally owns unregistration.</summary>
    public static void Unregister(SimpleMovingPlatform platform)
    {
        if (platform != null)
            Platforms.Remove(platform);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Platforms.Clear();
    }

    private void OnEnable()
    {
        _body = GetComponent<Rigidbody>();
        _origin = transform.position;
        _initialRotation = transform.rotation;
        InitialTickPosition = _origin;
        TransientPosition = _origin;
        FrameDelta = Vector3.zero;
        _hasTarget = false;
        _travel = 0f;
        Register(this);
    }

    private void OnDisable()
    {
        SetPose(TransientPosition);
        FrameDelta = Vector3.zero;
        Unregister(this);
    }

    /// <summary>Queues a world-space destination, overriding automatic motion for the next tick.</summary>
    public void SetTargetPosition(Vector3 worldPosition)
    {
        if (!IsFinite(worldPosition.x) || !IsFinite(worldPosition.y) || !IsFinite(worldPosition.z))
            return;

        _targetPosition = worldPosition;
        _hasTarget = true;
    }

    /// <summary>Restores the last simulation endpoint before fixed-tick physics queries.</summary>
    public void PrepareFixedInterpolation(bool syncTransforms = true)
    {
        InitialTickPosition = TransientPosition;
        FrameDelta = Vector3.zero;
        SetPose(TransientPosition);
        if (syncTransforms)
            Physics.SyncTransforms();
    }

    /// <summary>Advances the platform once. Call before solving actors, even when interpolation is off.</summary>
    public void StepFixed(float deltaTime, bool syncTransforms = true)
    {
        InitialTickPosition = TransientPosition;
        if (_hasTarget)
        {
            TransientPosition = _targetPosition;
            _hasTarget = false;
        }
        else if (autoMove && IsFinite(deltaTime) && deltaTime > 0f)
        {
            Vector3 offset = _initialRotation * localMoveOffset;
            float length = offset.magnitude;
            float speed = Mathf.Max(0f, KinematicMotorSettings.FiniteOr(moveSpeed, 0f));
            if (IsFinite(length) && length > 0.0001f && IsFinite(speed * deltaTime))
            {
                _travel = Mathf.Repeat(_travel + Mathf.Repeat(speed * deltaTime, length * 2f), length * 2f);
                TransientPosition = _origin + offset * (Mathf.PingPong(_travel, length) / length);
            }
        }

        FrameDelta = TransientPosition - InitialTickPosition;
        SetPose(TransientPosition);
        if (syncTransforms)
            Physics.SyncTransforms();
    }

    /// <summary>Steps active platforms and synchronizes their collider poses once for actor queries.</summary>
    public static bool StepAllRegistered(float deltaTime)
    {
        bool moved = false;
        for (int i = 0; i < Platforms.Count; i++)
        {
            SimpleMovingPlatform platform = Platforms[i];
            if (platform == null || !platform.isActiveAndEnabled)
                continue;
            platform.StepFixed(deltaTime, false);
            moved |= platform.FrameDelta.sqrMagnitude > 0f;
        }
        if (moved)
            Physics.SyncTransforms();
        return moved;
    }

    /// <summary>Displays the start of the latest tick without altering simulation state.</summary>
    public void ResetToInitialTickPose()
    {
        SetPose(InitialTickPosition);
    }

    /// <summary>Displays a clamped interpolation between the two authoritative tick endpoints.</summary>
    public void ApplyInterpolation(float alpha)
    {
        SetPose(Vector3.Lerp(InitialTickPosition, TransientPosition,
            Mathf.Clamp01(KinematicMotorSettings.FiniteOr(alpha, 0f))));
    }

    private void SetPose(Vector3 position)
    {
        if (_body != null && _body.isKinematic)
            _body.position = position;
        transform.position = position;
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
