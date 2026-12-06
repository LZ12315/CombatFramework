using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Owns the explicit fixed-step boundary around capsule motors and actor-on-actor resolution.
///
/// Fixed simulation contract:
/// Tick boundary setup -> Input/Control -> Action -> Motion -> Animation -> World -> Hit -> Finish
/// -> tick boundary teardown.
///
/// This is intentionally not a general-purpose callback or phase scheduler.
/// </summary>
[DefaultExecutionOrder(-101)]
[DisallowMultipleComponent]
[RequireComponent(typeof(ActorCollisionResolver))]
public sealed class CombatSimulationDriver : MonoBehaviour
{
    private static CombatSimulationDriver _owner;
    private static readonly List<ActorSimulationRuntime> RegisteredActors =
        new List<ActorSimulationRuntime>(32);

    private ActorCollisionResolver _collisionResolver;
    private readonly List<ActorSimulationRuntime> _tickActors =
        new List<ActorSimulationRuntime>(32);
    private bool _ownsSimulation;
    private bool _simulationFaulted;
    [SerializeField] private bool _interpolate = true;
    private float _lastInterpolationStartTime = -1f;
    private float _lastInterpolationDeltaTime = -1f;
    private readonly CombatHitBuffer _hitBuffer = new CombatHitBuffer();

    public bool IsSimulationOwner => _ownsSimulation;
    public bool IsSimulationFaulted => _simulationFaulted;
    internal static bool HasActiveSpeedEffectClock => _owner != null
        && _owner.isActiveAndEnabled && _owner._ownsSimulation && !_owner._simulationFaulted;

    internal static void RegisterActor(ActorSimulationRuntime runtime)
    {
        if (runtime != null && !RegisteredActors.Contains(runtime))
            RegisteredActors.Add(runtime);
    }

    internal static void UnregisterActor(ActorSimulationRuntime runtime)
    {
        if (runtime != null)
            RegisteredActors.Remove(runtime);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _owner = null;
        RegisteredActors.Clear();
    }

    private void Awake()
    {
        CacheDependencies();

        if (isActiveAndEnabled)
            AcquireSimulationOwnership();
    }

    private void OnEnable()
    {
        CacheDependencies();
        AcquireSimulationOwnership();
    }

    private void OnDisable()
    {
        ReleaseSimulationOwnership();
    }

    private void OnDestroy()
    {
        ReleaseSimulationOwnership();
    }

    private void FixedUpdate()
    {
        if (!_ownsSimulation || _simulationFaulted)
            return;

        SimulateFixedStep(Time.fixedDeltaTime);
    }

    private void LateUpdate()
    {
        if (!_ownsSimulation || _simulationFaulted || !_interpolate || _lastInterpolationDeltaTime <= 0f)
            return;
        float alpha = Mathf.Clamp01((Time.time - _lastInterpolationStartTime) / _lastInterpolationDeltaTime);
        var platforms = SimpleMovingPlatform.RegisteredPlatforms;
        for (int i = 0; i < platforms.Count; i++)
            platforms[i].ApplyInterpolation(alpha);
        for (int i = 0; i < RegisteredActors.Count; i++)
        {
            if (RegisteredActors[i].IsActive)
                RegisteredActors[i].ApplyInterpolation(alpha);
        }
    }

    /// <summary>
    /// Runs exactly one fixed world-motion step. FixedUpdate is intentionally the
    /// only entry point so gameplay code cannot accidentally simulate capsule motors twice.
    /// </summary>
    private void SimulateFixedStep(float deltaTime)
    {
        bool interpolationPrepared = false;
        Exception simulationException = null;

        try
        {
            CaptureActorSnapshot();
            if (!_ownsSimulation)
                throw new InvalidOperationException("Only the active CombatSimulationDriver can simulate capsule motors.");
            if (_collisionResolver == null)
                throw new InvalidOperationException("CombatSimulationDriver requires ActorCollisionResolver on the same GameObject.");
            if (deltaTime <= 0f || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
                throw new ArgumentOutOfRangeException(nameof(deltaTime), deltaTime, "Simulation delta time must be finite and positive.");
            if (!CombatSimulationTiming.IsGameplayFixedDeltaTime(deltaTime))
                throw new InvalidOperationException($"CombatSimulationDriver requires Time.fixedDeltaTime to be {CombatSimulationTiming.FixedDeltaTime:R} ({CombatSimulationTiming.FrameRate} Hz), but it was {deltaTime:R}.");

            ImpactSystem.Instance?.AdvanceFixedSpeedEffects();
            _hitBuffer.Begin();

            RunTickBoundarySetup(deltaTime, _interpolate, out interpolationPrepared);
            RunInputControlPhase(deltaTime);
            RunActionPhase(deltaTime);
            RunMotionPhase(deltaTime);
            RunAnimationPhase(deltaTime);
            RunWorldPhase(deltaTime);
            RunHitPhase();
            RunFinishPhase();
        }
        catch (Exception exception)
        {
            simulationException = exception;
            _simulationFaulted = true;
            AbortActorFrames();
        }
        finally
        {
            RunTickBoundaryTeardown(deltaTime, interpolationPrepared, ref simulationException);

            _tickActors.Clear();
            _hitBuffer.Clear();
        }

        if (simulationException != null)
        {
            _simulationFaulted = true;
            ImpactSystem.Instance?.ClearFixedSpeedEffects();
            Debug.LogException(simulationException, this);
        }
    }

    private void RunTickBoundarySetup(
        float deltaTime,
        bool interpolateThisStep,
        out bool interpolationPrepared)
    {
        interpolationPrepared = interpolateThisStep;
        // Restore authoritative poses even if interpolation was disabled since the last tick.
        var platforms = SimpleMovingPlatform.RegisteredPlatforms;
        for (int i = 0; i < platforms.Count; i++)
            platforms[i].PrepareFixedInterpolation(false);
        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].PrepareFixedInterpolation();
        Physics.SyncTransforms();
    }

    private void RunInputControlPhase(float deltaTime)
    {
        PlayerInputController.Instance?.SubmitLocomotionIntentForFixedTick();

        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].Control(deltaTime);
    }

    private void RunActionPhase(float deltaTime)
    {
        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].DecideAction();

        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].AdvanceAction(deltaTime);
    }

    private void RunAnimationPhase(float deltaTime)
    {
        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].EvaluateAnimation(deltaTime);
    }

    private void RunMotionPhase(float deltaTime)
    {
        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].PrepareMotion(deltaTime);
    }

    private void RunWorldPhase(float deltaTime)
    {
        SimpleMovingPlatform.StepAllRegistered(deltaTime);
        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].StepMotor(deltaTime);

        _collisionResolver.ResolveFixedStep();

        Physics.SyncTransforms();

        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].PublishWorldResult();

        // Realize/update Action presentation ranges at the final world position, before hit feedback.
        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].FlushActionEffects();
    }

    private void RunHitPhase()
    {
        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].QueryHits(_hitBuffer);

        _hitBuffer.Resolve();
    }

    private void RunFinishPhase()
    {
        for (int i = 0; i < _tickActors.Count; i++)
            _tickActors[i].FinishFrame();
    }

    private void RunTickBoundaryTeardown(
        float deltaTime,
        bool interpolationPrepared,
        ref Exception simulationException)
    {
        if (!interpolationPrepared)
            return;

        try
        {
            _lastInterpolationStartTime = Time.time;
            _lastInterpolationDeltaTime = deltaTime;
            var platforms = SimpleMovingPlatform.RegisteredPlatforms;
            for (int i = 0; i < platforms.Count; i++)
                platforms[i].ResetToInitialTickPose();
            for (int i = 0; i < _tickActors.Count; i++)
                _tickActors[i].ResetToInitialTickPose();
        }
        catch (Exception exception)
        {
            if (simulationException == null)
            {
                simulationException = exception;
                _simulationFaulted = true;
                AbortActorFrames();
            }
            else
            {
                Debug.LogException(exception, this);
            }
        }
    }

    private void CaptureActorSnapshot()
    {
        _tickActors.Clear();
        for (int i = RegisteredActors.Count - 1; i >= 0; i--)
        {
            ActorSimulationRuntime runtime = RegisteredActors[i];
            if (runtime == null || runtime.StableId == 0)
            {
                RegisteredActors.RemoveAt(i);
                continue;
            }

            if (runtime.IsActive)
                _tickActors.Add(runtime);
        }

        _tickActors.Sort((a, b) => a.StableId.CompareTo(b.StableId));
    }

    private void AbortActorFrames()
    {
        for (int i = 0; i < _tickActors.Count; i++)
        {
            try
            {
                _tickActors[i].CancelFrame();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }
    }

    private void CacheDependencies()
    {
        if (_collisionResolver == null)
            _collisionResolver = GetComponent<ActorCollisionResolver>();
    }

    private void AcquireSimulationOwnership()
    {
        if (!isActiveAndEnabled || _ownsSimulation)
            return;

        if (_collisionResolver == null)
        {
            Debug.LogError(
                "[CombatSimulationDriver] ActorCollisionResolver must be on the same GameObject.",
                this);
            enabled = false;
            return;
        }

        if (_owner != null && _owner != this)
        {
            Debug.LogError(
                $"[CombatSimulationDriver] Only one active Driver is allowed. Existing owner: '{_owner.name}'.",
                this);
            enabled = false;
            return;
        }

        _owner = this;
        _simulationFaulted = false;
        _ownsSimulation = true;
    }

    private void ReleaseSimulationOwnership()
    {
        if (!_ownsSimulation)
            return;

        _ownsSimulation = false;
        ImpactSystem.Instance?.ClearFixedSpeedEffects();
        for (int i = 0; i < RegisteredActors.Count; i++)
            RegisteredActors[i].ActionEffects.Clear();

        if (_owner == this)
            _owner = null;

        _simulationFaulted = false;
        _ownsSimulation = false;
    }
}
