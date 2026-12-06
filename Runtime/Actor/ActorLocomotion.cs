using UnityEngine;

[DisallowMultipleComponent]
public sealed partial class ActorLocomotion : MonoBehaviour
{
    [SerializeField] private Actor actor;
    [Header("Ground Movement")]
    [SerializeField] private LocomotionMovementConfig groundMovement = LocomotionMovementConfig.Default;
    [Header("Strafe Movement")]
    [SerializeField] private LocomotionStrafeConfig strafeMovement = LocomotionStrafeConfig.Default;
    [Header("Air Movement")]
    [SerializeField] private LocomotionAirConfig airMovement = LocomotionAirConfig.Default;
    [Header("Animation")]
    [SerializeField, Min(0f), Tooltip("Exponential smoothing time (seconds) for Animator TurnRate (deg/s). Zero disables smoothing.")]
    private float turnRateSmoothTime = 0.1f;

    private readonly LocomotionRunner _runner = new();
    private readonly LocomotionIntentBuffer _input = new();
    private LocomotionTickState _tick;
    private float _smoothedTurnRate;

    public LocomotionMovementConfig GroundMovement => groundMovement;
    public LocomotionStrafeConfig StrafeMovement => strafeMovement;
    public LocomotionAirConfig AirMovement => airMovement;
    public LocomotionMovementConfig CurrentMovementConfig { get; private set; } = LocomotionMovementConfig.Default;
    public LocomotionIntent EffectiveIntent => _runner.EffectiveIntent;
    public Vector3 DebugLocomotionVelocity => _runner.CachedVelocity;
    public float DebugLocomotionTargetYaw => _runner.TargetRotationYaw;

    public void SetMovementConfig(in LocomotionMovementConfig ground,
        in LocomotionStrafeConfig strafe, in LocomotionAirConfig air)
    {
        ground.Sanitize();
        strafe.ApplyTo(ground);
        air.ApplyTo(ground);
        groundMovement = ground;
        strafeMovement = strafe;
        airMovement = air;
    }

    private void Awake()
    {
        ResolveActor();
        _runner.Initialize(transform.rotation);
    }

    private void OnEnable()
    {
        _runner.SyncRotation(transform.rotation);
    }

    private void OnDisable()
    {
        CancelSimulation();
    }

    private void OnDestroy()
    {
        CancelSimulation();
    }

    internal void Bind(Actor owner)
    {
        if (owner != null)
            actor = owner;

        ResolveActor();
    }

    public void SetLocomotionIntent(in LocomotionIntent intent)
    {
        if (!isActiveAndEnabled)
            return;

        _input.Submit(intent);
    }

    /// <summary>Releases pending input. The locked tick remains unchanged; model velocity brakes through Motion.</summary>
    public void ClearLocomotionIntent() => _input.Clear();

    // Input lifetime is independent of the producer's update clock. One controller per Actor.
    internal void SetContinuousLocomotionIntent(in LocomotionIntent intent)
    {
        if (!isActiveAndEnabled)
            return;
        _input.Submit(intent, continuous: true);
    }

    internal void ReleaseContinuousLocomotionIntent() => _input.ReleaseContinuous();

    public bool TryGetControlIntent(out LocomotionIntent intent)
    {
        intent = _tick.IsControlLocked && _tick.HasControlIntent ? _tick.ControlIntent : LocomotionIntent.Idle;
        return _tick.IsControlLocked && _tick.HasControlIntent;
    }

    internal void SyncRotation(Quaternion rotation) => _runner.SyncRotation(rotation);

    /// <summary>Locks the one Intent snapshot shared by Action and Motion for this tick.</summary>
    public void BeginControlTick()
    {
        ResolveActor();
        if (actor == null)
            return;

        bool hasIntent = _input.Capture(out var intent, out bool continuous);
        _tick.Begin(intent, hasIntent, continuous);
    }

    public LocomotionMotionRequest BuildMotionRequest(in LocomotionMotionContext context)
    {
        if (_tick.IsMotionPrepared)
            return _tick.MotionRequest;
        if (!LocomotionDataValidation.IsFinite(context.EffectiveDeltaTime) || context.EffectiveDeltaTime <= 0f)
        {
            HoldControlTick();
            return default;
        }

        LocomotionIntent intent = _tick.IsControlLocked ? _tick.ControlIntent : LocomotionIntent.Idle;
        bool hasIntent = _tick.IsControlLocked && _tick.HasControlIntent;
        var activeConfig = !context.IsGrounded ? airMovement.ApplyTo(groundMovement)
            : hasIntent && intent.IsStrafe ? strafeMovement.ApplyTo(groundMovement) : groundMovement;
        if (!activeConfig.IsValid)
            throw new System.InvalidOperationException("Active locomotion movement configuration is invalid.");
        CurrentMovementConfig = activeConfig;
        Vector3 before = _runner.CachedVelocity;
        _runner.Prepare(intent, hasIntent, context, activeConfig);
        var request = new LocomotionMotionRequest(_runner.CachedVelocity, _runner.PendingRotation, true, true);
        _tick.CompleteMotion(request, new LocomotionMotionSnapshot(
            intent, hasIntent, before, _runner.CachedVelocity, _runner.PendingRotation, context));
        return _tick.MotionRequest;
    }

    internal void HoldControlTick()
    {
        if (_tick.IsControlLocked && _tick.HasControlIntent)
            _input.Hold(_tick.ControlIntent, _tick.FromContinuous);
        _tick = default;
    }

    internal void CancelControlTick()
    {
        ClearLocomotionIntent();
        _tick = default;
    }

    internal void CancelSimulation()
    {
#if UNITY_EDITOR
        ClearDebugTrace();
#endif
        CancelControlTick();
        _runner.ClearIntent();
        _smoothedTurnRate = 0f;
    }

    internal void UpdateAnimation(ActorAnimation animation, ActorMotor motor, float deltaTime)
    {
        if (!LocomotionDataValidation.IsFinite(deltaTime) || deltaTime <= 0f
            || _tick.IsAnimationSubmitted || !_tick.AnimationSnapshot.HasValue || animation == null)
            return;

        var snapshot = _tick.AnimationSnapshot.Value;
        float movementTimeScale = snapshot.Motor.MotionState.MovementTimeScale;
        float verticalSpeed = motor != null && movementTimeScale > 0f
            ? Vector3.Dot(motor.RequestedVelocity, snapshot.Motor.CharacterUp) / movementTimeScale : 0f;
        float rawTurnRate = CalculateRawTurnRate(snapshot);
        _smoothedTurnRate = SmoothTurnRate(_smoothedTurnRate, rawTurnRate, deltaTime, turnRateSmoothTime);
        var parameters = CalculateAnimatorParameters(snapshot, verticalSpeed, _smoothedTurnRate);
        _tick.MarkAnimationSubmitted();
        bool accepted = animation.SubmitLocomotionParameters(parameters);
#if UNITY_EDITOR
        TraceAnimationTick(snapshot, parameters, accepted);
#endif
    }

    internal static float CalculateRawTurnRate(in LocomotionMotionSnapshot snapshot)
    {
        float dt = snapshot.Motor.EffectiveDeltaTime;
        if (!LocomotionDataValidation.IsFinite(dt) || dt <= 0f)
            return 0f;

        Vector3 up = snapshot.Motor.CharacterUp;
        Vector3 beforeForward = Vector3.ProjectOnPlane(snapshot.Motor.CurrentWorldRotation * Vector3.forward, up);
        Vector3 afterForward = Vector3.ProjectOnPlane(snapshot.RotationAfterMotion * Vector3.forward, up);
        if (beforeForward.sqrMagnitude <= 0.0001f || afterForward.sqrMagnitude <= 0.0001f)
            return 0f;

        float deltaAngle = Vector3.SignedAngle(beforeForward, afterForward, up);
        float rawRate = deltaAngle / dt;
        return LocomotionDataValidation.IsFinite(rawRate) ? rawRate : 0f;
    }

    internal static float SmoothTurnRate(float current, float target, float deltaTime, float smoothTime)
    {
        if (!LocomotionDataValidation.IsFinite(target))
            return 0f;
        if (!LocomotionDataValidation.IsFinite(smoothTime) || smoothTime <= 0f)
            return target;

        float alpha = 1f - Mathf.Exp(-deltaTime / smoothTime);
        float next = Mathf.Lerp(current, target, alpha);
        return Mathf.Abs(target) < 0.001f && Mathf.Abs(next) < 0.01f ? 0f : next;
    }

    internal static LocomotionAnimatorParameters CalculateAnimatorParameters(
        in LocomotionMotionSnapshot snapshot, float verticalSpeed, float turnRate = 0f)
    {
        var policy = snapshot.Motor.MotionState;
        var intent = snapshot.Intent;
        Vector3 up = snapshot.Motor.CharacterUp;
        Quaternion currentRotation = snapshot.Motor.CurrentWorldRotation;
        bool grounded = snapshot.Motor.IsGrounded;
        bool blocked = policy.IsValid && (policy.BrakeLocomotion || policy.LocomotionScale <= 0f
            || (!grounded && policy.AirLocomotionScale <= 0f));
        float magnitude = 0f;
        Vector3 localInput = Vector3.zero;
        if (!blocked && snapshot.HasIntent && intent.MoveStrength > 0.01f
            && LocomotionDataValidation.IsFinite(intent.WorldMoveDirection))
        {
            Vector3 planarDir = Vector3.ProjectOnPlane(intent.WorldMoveDirection, up);
            if (planarDir.sqrMagnitude > 0.0001f)
            {
                planarDir.Normalize();
                magnitude = Mathf.Clamp01(intent.MoveStrength);
                localInput = Quaternion.Inverse(currentRotation) * (planarDir * magnitude);
            }
        }
        float scale = policy.IsValid ? policy.LocomotionScale * (grounded ? 1f : policy.AirLocomotionScale) : 1f;
        float horizontalSpeed = Vector3.ProjectOnPlane(snapshot.ModelVelocity * scale, up).magnitude;
        return new LocomotionAnimatorParameters(magnitude, turnRate, Mathf.Clamp(localInput.x, -1f, 1f),
            Mathf.Clamp(localInput.z, -1f, 1f), horizontalSpeed, verticalSpeed, grounded,
            snapshot.HasIntent && intent.IsStrafe);
    }

    private void ResolveActor()
    {
        if (actor == null)
            actor = GetComponent<Actor>();

        if (actor != null)
            actor.actorLocomotion = this;
    }

}
