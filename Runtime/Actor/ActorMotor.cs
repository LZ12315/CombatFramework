using System;
using UnityEngine;

[RequireComponent(typeof(CapsuleCollider))]
[DefaultExecutionOrder(-50)]
public class ActorMotor : MonoBehaviour
{
    [SerializeField] private Actor actor;

    [SerializeField, Tooltip("Horizontal impulse damping, in 1/second.")]
    private float _horizontalDrag = 5f;

    [SerializeField, Tooltip("Ballistic vertical velocity air drag, in 1/second.")]
    private float _verticalImpulseAirDrag;

    [SerializeField, Range(0.01f, 0.5f), Tooltip("Vertical velocity readout smoothing time on landing.")]
    private float _verticalSmoothTime = 0.1f;

    [Header("Jump")]
    [SerializeField, Tooltip("Maximum jump count. 2 means double jump.")]
    private int _maxJumpCount = 2;

    [SerializeField, Tooltip("Collision mask for capsule movement.")]
    private LayerMask _collisionMask = ~0;

    [Header("Kinematic Motor")]
    [SerializeField] private KinematicMotorSettings _motorSettings = KinematicMotorSettings.Default;

    [Header("Actor Push")]
    [SerializeField, Range(0.1f, 100f)]
    private float _actorPushMass = 1f;

    [SerializeField]
    private bool _canBeActorPushed = true;

    private readonly TranslationDomain _translation = new();
    private readonly RotationDomain _rotation = new();
    private readonly MotionPolicyState _policy = new();
    private readonly GroundingRuntime _grounding = new();
    private readonly VelocityReadout _velocity = new();

    private float _baseMovementTimeScale = 1f;
    private float _movementTimeScale = 1f;
    private readonly SpeedModifierStack _movementTimeScaleModifiers = new();

    private Vector3 _motorFrameStartWorldPosition;
    private Quaternion _motorFrameStartWorldRotation = Quaternion.identity;
    private Vector3 _requestedVelocity;
    private Quaternion _requestedRotation = Quaternion.identity;
    private Vector3 _actualWorldPosition;
    private Quaternion _actualWorldRotation = Quaternion.identity;
    private bool _motionPrepared;
    private bool _motionFrameOpen;
    private bool _preparedBySimulationRuntime;
    private bool _solvedGrounded;
    private float _simulationDeltaTime;
    private bool _motorPaused;
    private bool _motionFrozen;
    private bool _pendingForceUnground;
    private bool _forceUngroundedThisTick;
    private bool _pendingCeilingHit;
    private MotionStateSnapshot _intervalMotionState;
    private HorizontalMotionSource _intervalHorizontalSource = HorizontalMotionSource.Unknown;
    private bool _intervalGrounded;
    private bool _intervalHadImpulse;
    private bool _intervalHadPlatformCarry;
    private bool _intervalHadActorSeparation;
    private bool _motorSolvedThisFrame;
    private MotorMotionResult _lastMotionResult;

    private readonly KinematicCapsuleSolver _solver = new();
    private Func<Collider, bool> _colliderFilter;
    private Vector3 _initialTickPosition;
    private Quaternion _initialTickRotation = Quaternion.identity;
    private Vector3 _transientPosition;
    private Quaternion _transientRotation = Quaternion.identity;
    private KinematicGroundState _groundState = KinematicGroundState.Airborne;
    private KinematicGroundState _lastGroundState = KinematicGroundState.Airborne;
    private float _forceUngroundTimer;
    private float _defaultRadius;
    private float _defaultHeight;
    private Vector3 _defaultCenter;
    private bool _motorInitialized;

    public Vector3 InitialTickPosition => _initialTickPosition;
    public Quaternion InitialTickRotation => _initialTickRotation;
    public Vector3 TransientPosition => _transientPosition;
    public Quaternion TransientRotation => _transientRotation;
    public Vector3 CharacterUp => Vector3.up;
    public KinematicGroundState GroundContact => _groundState;
    public float CollisionOffset => Mathf.Clamp(KinematicMotorSettings.FiniteOr(
        _motorSettings.skinWidth, KinematicCapsuleSolver.DefaultCollisionOffset), 0.0001f, 0.25f);
    public CapsuleCollider Capsule { get; private set; }

    public float ActorPushMass => _actorPushMass;
    public bool CanBeActorPushed => _canBeActorPushed;
    public int MaxJumpCount => _maxJumpCount;

    public Vector3 CurrentVelocity => _velocity.CurrentVelocity;
    public Vector3 ActualSolvedVelocity => _velocity.CurrentVelocity;
    public MotorMotionResult LastMotionResult => _lastMotionResult;
    public Vector3 RequestedVelocity => _requestedVelocity;
    public Quaternion RequestedRotation => _requestedRotation;
    public Vector3 ActualWorldPosition => _actualWorldPosition;
    public Quaternion ActualWorldRotation => _actualWorldRotation;
    public float CurrentHorizontalSpeed => _velocity.CurrentHorizontalSpeed;
    public float CurrentVerticalSpeed => _velocity.CurrentVerticalSpeed;
    public ActorGroundState GroundState => _grounding.State;
    public bool IsGrounded => GroundState is ActorGroundState.Grounded or ActorGroundState.JustLanded;
    public bool IsAirborne => !IsGrounded;
    public int JumpCount => _grounding.JumpCount;

    public float MovementTimeScale => _movementTimeScale;
    public float BaseMovementTimeScale => _baseMovementTimeScale;
    public float ExternalMovementTimeScale => _movementTimeScaleModifiers.Value;

    public TranslationDomain Translation => _translation;
    public RotationDomain Rotation => _rotation;
    public MotionPolicyState MotionPolicy => _policy;
    public event Action OnLanded
    {
        add => _grounding.OnLanded += value;
        remove => _grounding.OnLanded -= value;
    }

    public event Action OnLeftGround
    {
        add => _grounding.OnLeftGround += value;
        remove => _grounding.OnLeftGround -= value;
    }

    public static ActorMotor GetActorMotor(Collider collider)
    {
        return collider != null ? collider.GetComponentInParent<ActorMotor>() : null;
    }

    public MotionOwner BeginTrajectoryRootMotion()
    {
        return _translation.BeginTrajectoryRootMotion();
    }

    public bool SubmitTrajectoryRootMotion(MotionOwner owner, Vector3 localPositionDelta)
    {
        localPositionDelta.y = 0f;
        return _translation.SubmitTrajectoryRootMotion(owner, localPositionDelta);
    }

    public void EndTrajectoryRootMotion(MotionOwner owner)
    {
        _translation.EndTrajectoryRootMotion(owner);
    }

    public bool BeginRootRotation(out MotionOwner owner)
    {
        return _rotation.BeginRootRotation(out owner);
    }

    public bool SubmitRootRotation(MotionOwner owner, Quaternion localYawDelta)
    {
        return _rotation.SubmitRootRotation(owner, localYawDelta);
    }

    public void EndRootRotation(MotionOwner owner)
    {
        if (_rotation.EndRootRotation(owner))
            SyncLocomotionRotationToCurrentPose();
    }

    public bool BeginScriptedRotation(out MotionOwner owner)
    {
        return _rotation.BeginScriptedRotation(out owner);
    }

    public bool SubmitScriptedRotation(MotionOwner owner, Quaternion localYawDelta)
    {
        return _rotation.SubmitScriptedRotation(owner, localYawDelta);
    }

    public void EndScriptedRotation(MotionOwner owner)
    {
        if (_rotation.EndScriptedRotation(owner))
            SyncLocomotionRotationToCurrentPose();
    }

    public bool TryBeginSelfRotation(out MotionOwner owner)
    {
        return BeginScriptedRotation(out owner);
    }

    public bool SubmitSelfRotation(MotionOwner owner, Quaternion localYawDelta)
    {
        return SubmitScriptedRotation(owner, localYawDelta);
    }

    public void EndSelfRotation(MotionOwner owner)
    {
        EndScriptedRotation(owner);
    }

    public void AddHorizontalImpulse(Vector3 velocity)
    {
        _translation.AddHorizontalImpulse(ProjectPlanar(velocity));
    }

    public MotionOwner BeginHorizontalVelocity()
    {
        return _translation.BeginHorizontalVelocity();
    }

    /// <summary>Evaluates only the winning owner's velocity on each Motor step, using movement-scaled time.</summary>
    public MotionOwner BeginHorizontalVelocity(Func<float, Vector3> velocityProvider)
    {
        return _translation.BeginHorizontalVelocity(velocityProvider);
    }

    public void SetHorizontalVelocity(MotionOwner owner, Vector3 velocity)
    {
        _translation.SetHorizontalVelocity(owner, ProjectPlanar(velocity));
    }

    public void EndHorizontalVelocity(MotionOwner owner)
    {
        _translation.EndHorizontalVelocity(owner);
    }

    public void AddVerticalImpulse(float upwardSpeed)
    {
        AddBallisticVerticalVelocity(upwardSpeed);
    }

    public void AddBallisticVerticalVelocity(float velocity)
    {
        _translation.AddBallisticVerticalVelocity(velocity);
        if (velocity > 0f)
            _pendingForceUnground = true;
    }

    public void SetBallisticVerticalVelocity(float velocity)
    {
        _translation.SetBallisticVerticalVelocity(velocity);
        if (velocity > 0f)
            _pendingForceUnground = true;
    }

    public MotionOwner BeginVerticalVelocity()
    {
        return _translation.BeginVerticalVelocity();
    }

    public void SetVerticalVelocity(MotionOwner owner, float verticalSpeed)
    {
        if (!_translation.SetVerticalVelocity(owner, verticalSpeed))
            return;

        if (_translation.IsTopVerticalVelocityOwner(owner)
            && verticalSpeed > 0.001f
            && GroundState is ActorGroundState.Grounded or ActorGroundState.JustLanded)
        {
            _pendingForceUnground = true;
        }
    }

    public void EndVerticalVelocity(MotionOwner owner)
    {
        _translation.EndVerticalVelocity(owner);
    }

    public MotionOwner BeginLocomotionScale(float scale)
    {
        return _policy.BeginLocomotionScale(scale);
    }

    public bool UpdateLocomotionScale(MotionOwner owner, float scale)
    {
        return _policy.UpdateLocomotionScale(owner, scale);
    }

    public bool EndLocomotionScale(MotionOwner owner)
    {
        return _policy.EndLocomotionScale(owner);
    }

    public MotionOwner BeginAirLocomotionScale(float scale)
    {
        return _policy.BeginAirLocomotionScale(scale);
    }

    public bool UpdateAirLocomotionScale(MotionOwner owner, float scale)
    {
        return _policy.UpdateAirLocomotionScale(owner, scale);
    }

    public bool EndAirLocomotionScale(MotionOwner owner)
    {
        return _policy.EndAirLocomotionScale(owner);
    }

    public MotionOwner BeginGravityScale(float scale)
    {
        return _policy.BeginGravityScale(scale);
    }

    public bool UpdateGravityScale(MotionOwner owner, float scale)
    {
        return _policy.UpdateGravityScale(owner, scale);
    }

    public bool EndGravityScale(MotionOwner owner)
    {
        return _policy.EndGravityScale(owner);
    }

    public void SetMovementTimeScale(float scale)
    {
        _baseMovementTimeScale = SanitizeMovementTimeScale(scale);
        RefreshMovementTimeScale();
    }

    public SpeedModifierToken AddMovementTimeScaleModifier(
        float scale,
        SpeedModifierBlendMode blendMode = SpeedModifierBlendMode.Min,
        string debugName = null)
    {
        SpeedModifierToken token = _movementTimeScaleModifiers.Add(scale, blendMode, debugName);
        RefreshMovementTimeScale();
        return token;
    }

    public bool UpdateMovementTimeScaleModifier(
        SpeedModifierToken token,
        float scale,
        SpeedModifierBlendMode blendMode = SpeedModifierBlendMode.Min,
        string debugName = null)
    {
        bool updated = _movementTimeScaleModifiers.Update(token, scale, blendMode, debugName);
        if (updated)
            RefreshMovementTimeScale();

        return updated;
    }

    public bool RemoveMovementTimeScaleModifier(SpeedModifierToken token)
    {
        bool removed = _movementTimeScaleModifiers.Remove(token);
        if (removed)
            RefreshMovementTimeScale();

        return removed;
    }

    public void ClearMovementTimeScaleModifiers()
    {
        if (_movementTimeScaleModifiers.Count == 0)
            return;

        _movementTimeScaleModifiers.Clear();
        RefreshMovementTimeScale();
    }

    public bool CanJump()
    {
        return _grounding.CanJump(_maxJumpCount);
    }

    public void ConsumeJump()
    {
        _grounding.ConsumeJump();
    }

    private void Awake()
    {
        actor = actor != null ? actor : GetComponent<Actor>();

        EnsureMotorInitialized();
        PublishResolvedWorldPose();

        if (actor != null)
            actor.actorMotor = this;

        RefreshMovementTimeScale();
    }

    private void OnValidate()
    {
        _motorSettings.Sanitize();
        Capsule = GetComponent<CapsuleCollider>();
        if (Capsule != null)
        {
            Capsule.direction = 1;
            Capsule.hideFlags &= ~HideFlags.NotEditable;
        }
    }

    // EditMode AddComponent callers can use the motion API before Unity invokes Awake.
    private void EnsureMotorInitialized()
    {
        if (_motorInitialized)
            return;
        OnValidate();
        _colliderFilter = IsColliderValidForCollisions;
        _defaultRadius = Capsule.radius;
        _defaultHeight = Capsule.height;
        _defaultCenter = Capsule.center;
        _initialTickPosition = _transientPosition = transform.position;
        _initialTickRotation = _transientRotation = _requestedRotation = transform.rotation;
        _motorInitialized = true;
    }

    public void SetPosition(Vector3 position, bool bypassInterpolation = true)
    {
        EnsureMotorInitialized();
        _transientPosition = position;
        transform.position = position;
        if (bypassInterpolation)
            _initialTickPosition = _actualWorldPosition = position;
        PublishResolvedWorldPose();
    }

    public void SetRotation(Quaternion rotation, bool bypassInterpolation = true)
    {
        EnsureMotorInitialized();
        _transientRotation = rotation;
        transform.rotation = rotation;
        if (bypassInterpolation)
            _initialTickRotation = _actualWorldRotation = rotation;
        PublishResolvedWorldPose();
    }

    public void ForceUnground(float duration = 0.1f)
    {
        _forceUngroundTimer = Mathf.Max(_forceUngroundTimer, Mathf.Max(0f, duration));
        MarkForcedUngroundedThisTick();
    }

    public bool SweepCapsule(Vector3 position, Vector3 direction, float distance, out RaycastHit closestHit)
    {
        EnsureMotorInitialized();
        return _solver.Sweep(position, Capsule.radius, Capsule.height, Capsule.center,
            direction, distance, _collisionMask, Capsule, _colliderFilter, out closestHit);
    }

    public bool TrySetCapsuleDimensions(float height, float radius, float yOffset)
    {
        return TrySetCapsuleDimensions(height, radius, new Vector3(0f, yOffset, 0f));
    }

    private bool TrySetCapsuleDimensions(float height, float radius, Vector3 center)
    {
        EnsureMotorInitialized();
        float oldRadius = Capsule.radius;
        float oldHeight = Capsule.height;
        Vector3 oldCenter = Capsule.center;
        if (!_solver.TrySetCapsuleDimensions(Capsule, _transientPosition, height, radius,
                center, _collisionMask, _colliderFilter, CollisionOffset))
            return false;
        if (oldRadius != Capsule.radius || oldHeight != Capsule.height || oldCenter != Capsule.center)
            Physics.SyncTransforms();
        return true;
    }

    public bool ResetCapsuleDimensions()
    {
        EnsureMotorInitialized();
        return TrySetCapsuleDimensions(_defaultHeight, _defaultRadius, _defaultCenter);
    }

    private void OnEnable()
    {
        ActorCollisionResolver.Register(this);
    }

    private void OnDisable()
    {
        CancelPreparedMotion();
        ActorCollisionResolver.Unregister(this);
        ClearMovementTimeScaleModifiers();
    }

    public void PrepareMotion(float simulationDeltaTime)
    {
        BeginMotion(simulationDeltaTime);
        ComposeMotion(default);
    }

    public MotionStateSnapshot ReadMotionState() => new MotionStateSnapshot(
        _policy.LocomotionScale, _policy.AirLocomotionScale, _policy.GravityScale,
        MovementTimeScale, _translation.HasHorizontalVelocityOwner,
        _translation.HasTrajectoryRootMotionOwner,
        _rotation.DebugRootRotationOwnerCount > 0, _rotation.DebugScriptedRotationOwnerCount > 0,
        _policy.BrakeLocomotion, _policy.LockLocomotionRotation, _policy.LocomotionTurnSpeedLimit);

    public LocomotionMotionContext BeginMotion(float simulationDeltaTime)
    {
        return BeginMotionInternal(simulationDeltaTime, true);
    }

    private LocomotionMotionContext BeginMotionInternal(float simulationDeltaTime, bool preparedBySimulationRuntime)
    {
        EnsureMotorInitialized();

        bool forcedUngroundRequested = _forceUngroundedThisTick;
        if (_motionFrameOpen)
            CancelPreparedMotion();

        _motorFrameStartWorldPosition = _transientPosition;
        _motorFrameStartWorldRotation = _transientRotation;
        _requestedVelocity = Vector3.zero;
        _requestedRotation = _motorFrameStartWorldRotation;
        _simulationDeltaTime = simulationDeltaTime;
        _preparedBySimulationRuntime = preparedBySimulationRuntime;
        _motorPaused = simulationDeltaTime <= 0f;
        _motionFrozen = _motorPaused || MovementTimeScale <= 0f;
        _motorSolvedThisFrame = false;
        _intervalHadActorSeparation = false;

        _forceUngroundedThisTick = forcedUngroundRequested;
        if (!_motionFrozen)
        {
            _translation.BeginMotionTick();
            _rotation.BeginMotionTick();

            if (ConsumeForceUngroundRequest())
            {
                ForceUnground(0.1f);
            }
        }

        bool grounded = _lastGroundState.IsStableOnGround && !_forceUngroundedThisTick && _forceUngroundTimer <= 0f;
        float motionDeltaTime = Mathf.Max(0f, simulationDeltaTime) * MovementTimeScale;
        _intervalGrounded = grounded;
        _intervalMotionState = ReadMotionState();
        _intervalHorizontalSource = HorizontalMotionSource.Unknown;
        _intervalHadImpulse = false;
        _intervalHadPlatformCarry = false;
        _motionFrameOpen = true;
        return new LocomotionMotionContext(motionDeltaTime, GroundState, CharacterUp,
            _motorFrameStartWorldRotation, _lastMotionResult, _intervalMotionState);
    }

    public void ComposeMotion(in LocomotionMotionRequest request)
    {
        if (!_motionFrameOpen)
            return;

        if (!_motionFrozen)
        {
            float motionDeltaTime = Mathf.Max(0f, _simulationDeltaTime) * MovementTimeScale;
            _translation.StepHorizontalDrag(motionDeltaTime, _horizontalDrag);
            _translation.StepBallistic(motionDeltaTime, _intervalGrounded, _pendingCeilingHit,
                _policy.GravityScale, _verticalImpulseAirDrag);
            _pendingCeilingHit = false;

            Quaternion locomotionRotation = request.HasRotation ? request.TargetWorldRotation : _motorFrameStartWorldRotation;
            if (_policy.LockLocomotionRotation) locomotionRotation = _motorFrameStartWorldRotation;
            else if (_policy.LocomotionTurnSpeedLimit > 0f)
                locomotionRotation = Quaternion.RotateTowards(_motorFrameStartWorldRotation, locomotionRotation,
                    _policy.LocomotionTurnSpeedLimit * motionDeltaTime);
            // Only constrain the fallback proposal. Scripted/Root rotation keeps its existing authority.
            _rotation.Prepare(_motorFrameStartWorldRotation, locomotionRotation);
            _requestedRotation = _rotation.RequestedRotation;

            Vector3 locomotionVelocity = request.HasVelocity ? request.WorldPlanarVelocity : Vector3.zero;
            locomotionVelocity *= _policy.LocomotionScale;
            if (!_intervalGrounded)
                locomotionVelocity *= _policy.AirLocomotionScale;

            _requestedVelocity = ComposeMotorVelocity(
                locomotionVelocity,
                request.HasVelocity,
                _intervalGrounded,
                _motorFrameStartWorldRotation,
                _simulationDeltaTime);
        }

        _motionPrepared = true;
    }

    public void CancelPreparedMotion()
    {
        if (!_motionFrameOpen)
            return;

        _motionPrepared = false;
        _motionFrameOpen = false;
        _preparedBySimulationRuntime = false;
        _requestedVelocity = Vector3.zero;
        _requestedRotation = _motorInitialized ? _transientRotation : transform.rotation;
        _motorPaused = false;
        _motionFrozen = false;
        _forceUngroundedThisTick = false;
        _intervalHorizontalSource = HorizontalMotionSource.Unknown;
        _intervalHadActorSeparation = false;
    }

    internal void PrepareFixedInterpolation()
    {
        EnsureMotorInitialized();
        _initialTickPosition = _transientPosition;
        _initialTickRotation = _transientRotation;
        transform.SetPositionAndRotation(_transientPosition, _transientRotation);
    }

    internal void StepMotorSimulation(float deltaTime)
    {
        EnsureMotorInitialized();
        if (!_motionPrepared)
        {
            BeginMotionInternal(deltaTime, false);
            ComposeMotion(default);
        }

        bool forcedUnground = _forceUngroundedThisTick || _forceUngroundTimer > 0f;
        _forceUngroundTimer = Mathf.Max(0f, _forceUngroundTimer - Mathf.Max(0f, deltaTime));
        _transientRotation = _requestedRotation;
        _solver.SolveStep(ref _transientPosition, _motorPaused ? Vector3.zero : _requestedVelocity,
            deltaTime, Capsule.radius, Capsule.height, Capsule.center, in _motorSettings,
            _collisionMask, Capsule, _colliderFilter, _lastGroundState.IsStableOnGround,
            _lastGroundState.GroundCollider, forcedUnground, out _groundState);
        transform.SetPositionAndRotation(_transientPosition, _transientRotation);
        if (_groundState.HitCeiling)
            _pendingCeilingHit = true;
        _grounding.ApplyGrounding(_groundState.IsStableOnGround, _lastGroundState.IsStableOnGround);
        _solvedGrounded = _groundState.IsStableOnGround && !forcedUnground;
        _motorSolvedThisFrame = true;
        _intervalHadPlatformCarry |= _groundState.HadPlatformCarry;
        _lastGroundState = _groundState;
        _motionPrepared = false;
        PublishResolvedWorldPose();

        if (!_preparedBySimulationRuntime)
            PublishWorldResult();
    }

    internal void ResetToInitialTickPose()
    {
        if (_motorSettings.interpolate)
            transform.SetPositionAndRotation(_initialTickPosition, _initialTickRotation);
    }

    internal void ApplyInterpolation(float alpha)
    {
        if (_motorSettings.interpolate)
            transform.SetPositionAndRotation(Vector3.Lerp(_initialTickPosition, _transientPosition, alpha),
                Quaternion.Slerp(_initialTickRotation, _transientRotation, alpha));
    }

    public bool IsColliderValidForCollisions(Collider coll)
    {
        if (coll == null)
            return false;
        ActorMotor otherMotor = GetActorMotor(coll);
        if (otherMotor != null && otherMotor != this)
            return false;

        return (_collisionMask & (1 << coll.gameObject.layer)) != 0;
    }

    public void PublishWorldResult()
    {
        if (!_motionFrameOpen)
            return;

        if (_motionPrepared)
        {
            _solvedGrounded = _lastGroundState.IsStableOnGround
                              && !_forceUngroundedThisTick && _forceUngroundTimer <= 0f;
            _motionPrepared = false;
        }

        Vector3 solvedVelocity = ComputeSolvedVelocity(_simulationDeltaTime);
        _velocity.Publish(
            solvedVelocity,
            CharacterUp,
            _solvedGrounded,
            Mathf.Max(0f, _simulationDeltaTime),
            _verticalSmoothTime);

        _lastMotionResult = _simulationDeltaTime > 0f
            ? new MotorMotionResult(solvedVelocity, _intervalHorizontalSource, _intervalMotionState,
                _intervalGrounded, _solvedGrounded, _intervalHadImpulse, _intervalHadPlatformCarry,
                _intervalHadActorSeparation, !_motorSolvedThisFrame)
            : default;

        PublishResolvedWorldPose();
        _motionFrameOpen = false;
        _preparedBySimulationRuntime = false;
        _motorPaused = false;
        _motionFrozen = false;
        _forceUngroundedThisTick = false;
    }

    internal void PublishResolvedWorldPose()
    {
        _actualWorldPosition = _motorInitialized ? _transientPosition : transform.position;
        _actualWorldRotation = _motorInitialized ? _transientRotation : transform.rotation;
    }

    internal void MarkActorSeparation()
    {
        if (_motionFrameOpen)
            _intervalHadActorSeparation = true;
    }

    private Vector3 ComposeMotorVelocity(
        Vector3 locomotionVelocity,
        bool hasLocomotionVelocity,
        bool isGrounded,
        Quaternion tickStartRotation,
        float deltaTime)
    {
        if (deltaTime <= 0f)
            return Vector3.zero;

        float timeScale = _movementTimeScale;
        Vector3 characterUp = CharacterUp;
        Vector3 horizontal = _translation.ComposeHorizontalMotion(
            locomotionVelocity, hasLocomotionVelocity, tickStartRotation, timeScale, deltaTime,
            out _intervalHorizontalSource, out _intervalHadImpulse);

        horizontal = Vector3.ProjectOnPlane(horizontal, characterUp);
        float vertical = _translation.ComposeVertical(timeScale);

        if (isGrounded)
        {
            horizontal = KinematicCapsuleSolver.GetDirectionTangentToSurface(
                horizontal, _lastGroundState.GroundNormal) * horizontal.magnitude;
            vertical = 0f;
        }

        return horizontal + characterUp * vertical;
    }

    private bool ConsumeForceUngroundRequest()
    {
        bool result = _pendingForceUnground;
        _pendingForceUnground = false;
        return result;
    }

    private void MarkForcedUngroundedThisTick()
    {
        _forceUngroundedThisTick = true;
        _grounding.ForceUngroundNow();
    }

    private Vector3 ComputeSolvedVelocity(float deltaTime)
    {
        if (_motorPaused || deltaTime <= 0f)
            return Vector3.zero;

        return (_transientPosition - _motorFrameStartWorldPosition) / deltaTime;
    }

    private void RefreshMovementTimeScale()
    {
        _movementTimeScale = SanitizeMovementTimeScale(
            _baseMovementTimeScale * _movementTimeScaleModifiers.Value);
    }

    private void SyncLocomotionRotationToCurrentPose()
    {
        Quaternion rotation = _motorInitialized ? _transientRotation : transform.rotation;
        if (actor != null && actor.actorLocomotion != null)
            actor.actorLocomotion.SyncRotation(rotation);
    }

    private Vector3 ProjectPlanar(Vector3 velocity)
    {
        Vector3 characterUp = CharacterUp;
        return Vector3.ProjectOnPlane(velocity, characterUp);
    }

    private static float SanitizeMovementTimeScale(float scale)
    {
        if (float.IsNaN(scale) || float.IsInfinity(scale))
            return 1f;

        return Mathf.Max(0f, scale);
    }

#if UNITY_EDITOR
    public string GetMovementTimeScaleModifierDebugText()
    {
        return _movementTimeScaleModifiers.GetDebugText();
    }
#endif
}
