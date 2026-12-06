using Animancer;
using UnityEngine.Animations;
using UnityEngine;
using UnityEngine.Playables;

[DisallowMultipleComponent]
public sealed class ActorAnimation : MonoBehaviour
{
    private const int LocomotionBaseLayerIndex = 0;
    private const int ActionOverrideLayerIndex = 1;

    [SerializeField] private Actor actor;
    [SerializeField] private AnimancerComponent animancer;
    [SerializeField] private RuntimeAnimatorController locomotionController;
    [SerializeField, Min(0f), Tooltip("Seconds to fade the last displayed Action pose back to locomotion. Zero switches immediately. Uses the animation clock, not real time.")]
    private float actionLocomotionBlendDuration = 0.15f;

    private enum ActionLayerPhase { Inactive, Playing, FadingOut }

    private int _nextActionOwnerId;
    private int _activeActionOwnerId;
    private bool _actionOwnerActive;
    private bool _hasActionPoseThisTick;
    private bool _hasPreviousUpdateMode;
    private DirectorUpdateMode _previousUpdateMode;

    private AnimancerLayer _baseLayer;
    private AnimancerLayer _actionLayer;
    private AnimancerState _actionState;
    private AnimationClip _actionStateClip;
    private ActionLayerPhase _actionLayerPhase;
    private AnimancerState _evaluatedActionState;
    private double _evaluatedActionTime;
    private ControllerState _locomotionControllerState;
    private AnimatorControllerPlayable _parameterPlayable;
    private int _parameterMask;

    public RuntimeAnimatorController LocomotionController
    {
        get => locomotionController;
        set
        {
            if (locomotionController == value) return;
            locomotionController = value;
            ReleaseLocomotionController();
            if (!isActiveAndEnabled) return;
            ResolveDependencies();
            ApplyManualUpdateMode();
            EnsureLayers();
        }
    }

    public Animator Animator
    {
        get
        {
            if (animancer == null)
                ResolveDependencies();
            return animancer != null ? animancer.Animator : GetComponentInChildren<Animator>();
        }
    }

    public bool HasActiveActionOwner => _actionOwnerActive;
    internal int ActiveActionOwnerId => _actionOwnerActive ? _activeActionOwnerId : 0;

    private void Awake()
    {
        ResolveDependencies();
        ApplyManualUpdateMode();
        EnsureLayers();
    }

    private void OnEnable()
    {
        ResolveDependencies();
        ApplyManualUpdateMode();
        EnsureLayers();
    }

    private void OnDisable()
    {
        ClearAnimationState();
        RestoreUpdateMode();
    }

    private void OnDestroy()
    {
        ClearAnimationState();
        RestoreUpdateMode();
    }

    internal void Bind(Actor owner)
    {
        if (owner != null)
            actor = owner;

        ResolveDependencies();
        ApplyManualUpdateMode();
        EnsureLayers();
    }

    internal bool SubmitLocomotionParameters(in LocomotionAnimatorParameters parameters)
    {
        if (!isActiveAndEnabled) return false;
        ResolveDependencies();
        ApplyManualUpdateMode();
        EnsureLayers();
        if (!IsLive(_locomotionControllerState)) return false;
        var playable = _locomotionControllerState.Playable;
        if ((_parameterMask & (1 << 0)) != 0) playable.SetFloat(LocomotionAnimatorParameterNames.InputMagnitudeHash, parameters.InputMagnitude);
        if ((_parameterMask & (1 << 1)) != 0) playable.SetFloat(LocomotionAnimatorParameterNames.TurnRateHash, parameters.TurnRate);
        if ((_parameterMask & (1 << 2)) != 0) playable.SetFloat(LocomotionAnimatorParameterNames.LocalInputXHash, parameters.LocalInputX);
        if ((_parameterMask & (1 << 3)) != 0) playable.SetFloat(LocomotionAnimatorParameterNames.LocalInputZHash, parameters.LocalInputZ);
        if ((_parameterMask & (1 << 4)) != 0) playable.SetFloat(LocomotionAnimatorParameterNames.HorizontalSpeedHash, parameters.HorizontalSpeed);
        if ((_parameterMask & (1 << 5)) != 0) playable.SetFloat(LocomotionAnimatorParameterNames.VerticalSpeedHash, parameters.VerticalSpeed);
        if ((_parameterMask & (1 << 6)) != 0) playable.SetBool(LocomotionAnimatorParameterNames.IsGroundedHash, parameters.IsGrounded);
        if ((_parameterMask & (1 << 7)) != 0) playable.SetBool(LocomotionAnimatorParameterNames.IsStrafeHash, parameters.IsStrafe);
        return true;
    }

    private void EnsureLocomotionController()
    {
        if (!IsLive(_baseLayer)) return;
        if (locomotionController == null)
        {
            ReleaseLocomotionController();
            return;
        }
        if (!IsLive(_locomotionControllerState) || _locomotionControllerState.Graph != _baseLayer.Graph
            || _locomotionControllerState.Controller != locomotionController)
        {
            ReleaseLocomotionController();
            _locomotionControllerState = new ControllerState(locomotionController);
            // Attach before inspecting parameters: ControllerState creates its playable on attachment.
            _baseLayer.Play(_locomotionControllerState, 0f);
        }
        else if (_baseLayer.CurrentState != _locomotionControllerState || !_locomotionControllerState.IsPlaying)
        {
            _baseLayer.Play(_locomotionControllerState, 0f);
        }
        var playable = _locomotionControllerState.Playable;
        if (!_parameterPlayable.Equals(playable))
            CacheLocomotionParameters(playable);
    }

    private void CacheLocomotionParameters(AnimatorControllerPlayable playable)
    {
        _parameterMask = 0;
        int count = playable.GetParameterCount();
        if (count == 0)
            return;
        _parameterPlayable = playable;
        for (int i = 0; i < count; i++)
        {
            var parameter = playable.GetParameter(i);
            if (parameter.nameHash == LocomotionAnimatorParameterNames.InputMagnitudeHash
                && parameter.type == AnimatorControllerParameterType.Float) _parameterMask |= 1 << 0;
            if (parameter.nameHash == LocomotionAnimatorParameterNames.TurnRateHash
                && parameter.type == AnimatorControllerParameterType.Float) _parameterMask |= 1 << 1;
            if (parameter.nameHash == LocomotionAnimatorParameterNames.LocalInputXHash
                && parameter.type == AnimatorControllerParameterType.Float) _parameterMask |= 1 << 2;
            if (parameter.nameHash == LocomotionAnimatorParameterNames.LocalInputZHash
                && parameter.type == AnimatorControllerParameterType.Float) _parameterMask |= 1 << 3;
            if (parameter.nameHash == LocomotionAnimatorParameterNames.HorizontalSpeedHash
                && parameter.type == AnimatorControllerParameterType.Float) _parameterMask |= 1 << 4;
            if (parameter.nameHash == LocomotionAnimatorParameterNames.VerticalSpeedHash
                && parameter.type == AnimatorControllerParameterType.Float) _parameterMask |= 1 << 5;
            if (parameter.nameHash == LocomotionAnimatorParameterNames.IsGroundedHash
                && parameter.type == AnimatorControllerParameterType.Bool) _parameterMask |= 1 << 6;
            if (parameter.nameHash == LocomotionAnimatorParameterNames.IsStrafeHash
                && parameter.type == AnimatorControllerParameterType.Bool) _parameterMask |= 1 << 7;
        }
    }

    private void ReleaseLocomotionController()
    {
        if (IsLive(_locomotionControllerState)) _locomotionControllerState.Destroy();
        _locomotionControllerState = null;
        _parameterPlayable = default;
        _parameterMask = 0;
    }

    private static bool IsLive(AnimancerNode node) =>
        node != null && node.Graph != null && node.Graph.PlayableGraph.IsValid() && node.Playable.IsValid();

    // Manual evaluations can occur repeatedly in one Unity frame; read the playable clock.
    private static double EvaluatedTime(AnimancerState state) =>
        state.Playable.IsValid() ? state.RawTime : state.TimeD;

    internal ActorAnimationActionOwner BeginActionOverride()
    {
        ResolveDependencies();
        ApplyManualUpdateMode();
        EnsureLayers();

        // A new Action owns a fresh visual session, including when it interrupts an exit fade.
        ClearActionLayer();
        _actionOwnerActive = true;
        _activeActionOwnerId = ++_nextActionOwnerId;
        _hasActionPoseThisTick = false;
        return new ActorAnimationActionOwner(_activeActionOwnerId);
    }

    internal void EndActionOverride(ActorAnimationActionOwner owner)
    {
        if (!IsActiveOwner(owner))
            return;

        _actionOwnerActive = false;
        _activeActionOwnerId = 0;
        _hasActionPoseThisTick = false;
        FadeOutActionLayer();
    }

    internal void BeginFixedAnimationTick()
    {
        _hasActionPoseThisTick = false;
    }

    internal void CancelFixedAnimationTick()
    {
        _actionOwnerActive = false;
        _activeActionOwnerId = 0;
        _hasActionPoseThisTick = false;
        ClearActionLayer();
    }

    /// <summary>Submits an ActionRuntime pose directly from its AnimationClip.</summary>
    internal bool SubmitActionClipPose(ActorAnimationActionOwner owner, AnimationClip clip, float sampleTime)
    {
        if (!IsActiveOwner(owner) || clip == null || float.IsNaN(sampleTime) || float.IsInfinity(sampleTime))
            return false;

        if (_hasActionPoseThisTick)
        {
            Debug.LogError(
                "[ActorAnimation] Multiple Action Pose submissions were received for one Actor in the same combat tick. " +
                "Animation pose overlap is an authoring error.",
                this);
            return false;
        }

        ResolveDependencies();
        ApplyManualUpdateMode();
        EnsureLayers();
        if (_actionLayer == null)
            return false;

        if (_actionState == null || _actionStateClip != clip)
        {
            _actionState = _actionLayer.Play(clip);
            _actionStateClip = clip;
        }

        if (_actionState == null)
            return false;

        // A pose returning after an animation gap cancels its visual fade, not its logical owner.
        _actionLayer.CancelFade();
        _actionLayer.Weight = 1f;
        _actionLayerPhase = ActionLayerPhase.Playing;
        _actionState.Speed = 0f;
        _actionState.Time = Mathf.Clamp(sampleTime, 0f, clip.length);
        _actionState.IsPlaying = true;
        _hasActionPoseThisTick = true;
        return true;
    }

    internal void Evaluate(float deltaSeconds)
    {
        ResolveDependencies();
        if (animancer == null)
            return;

        ApplyManualUpdateMode();
        EnsureLayers();

        // Missing timeline poses may fade visually without ending the Action's gameplay ownership.
        if (!_actionOwnerActive || !_hasActionPoseThisTick)
            FadeOutActionLayer();

        float dt = LocomotionDataValidation.IsFinite(deltaSeconds) ? Mathf.Max(0f, deltaSeconds) : 0f;
        animancer.Evaluate(dt);
        if (_actionLayerPhase == ActionLayerPhase.Playing)
        {
            _evaluatedActionState = _actionState;
            _evaluatedActionTime = EvaluatedTime(_actionState);
        }
        else if (_actionLayerPhase == ActionLayerPhase.FadingOut && _actionLayer.Weight <= 0f)
        {
            ClearActionLayer();
        }
    }

#if UNITY_EDITOR
    [ContextMenu("Debug/Log Current Locomotion State")]
    private void LogCurrentLocomotionState()
    {
        var motor = actor != null ? actor.actorMotor : GetComponentInParent<ActorMotor>();
        Debug.Log($"[LocomotionLive] {(actor != null ? actor.name : name)}: motorGrounded={motor?.IsGrounded} ({motor?.GroundState}), {DescribeEvaluatedLocomotionLayers()}", this);
    }

    internal string DescribeEvaluatedLocomotionLayers()
    {
        if (!IsLive(_locomotionControllerState)) return "Layer0=unavailable";
        var playable = _locomotionControllerState.Playable;
        if (playable.GetLayerCount() == 0) return "Layer0=empty controller";
        var state = playable.GetCurrentAnimatorStateInfo(0);
        var clips = playable.GetCurrentAnimatorClipInfo(0);
        string clipName = clips.Length > 0 && clips[0].clip != null ? $"{clips[0].clip.name}(w={clips[0].weight:F2})" : "none";
        bool inTr = playable.IsInTransition(0);
        string trDesc = "none";
        if (inTr)
        {
            var next = playable.GetNextAnimatorStateInfo(0);
            var nClips = playable.GetNextAnimatorClipInfo(0);
            string nClip = nClips.Length > 0 && nClips[0].clip != null ? $"{nClips[0].clip.name}(w={nClips[0].weight:F2})" : "none";
            var tr = playable.GetAnimatorTransitionInfo(0);
            trDesc = $"next={next.fullPathHash}(t={next.normalizedTime:F3},len={next.length:F3},clip={nClip}), tr(t={tr.normalizedTime:F3},dur={tr.duration:F3},unit={tr.durationUnit})";
        }
        bool hasGrounded = (_parameterMask & (1 << 6)) != 0;
        bool hasInput = (_parameterMask & (1 << 0)) != 0;
        return $"Layer0={locomotionController.name}, w={_baseLayer.Weight:F2}, cur={state.fullPathHash}(t={state.normalizedTime:F3},len={state.length:F3},clip={clipName}), "
            + $"tr={inTr}[{trDesc}], mask=0x{_parameterMask:X}, "
            + $"IsGrounded={(hasGrounded ? playable.GetBool(LocomotionAnimatorParameterNames.IsGroundedHash).ToString() : "n/a")}, "
            + $"Input={(hasInput ? playable.GetFloat(LocomotionAnimatorParameterNames.InputMagnitudeHash).ToString("F2") : "n/a")}, "
            + $"graph=({animancer.Graph.UpdateMode},playing={animancer.Graph.IsGraphPlaying}), L1w={_actionLayer?.Weight ?? 0f:F2}";
    }
#endif

    private bool IsActiveOwner(ActorAnimationActionOwner owner)
    {
        return owner.IsValid
               && _actionOwnerActive
               && owner.Id == _activeActionOwnerId;
    }

    private void ClearAnimationState()
    {
        ReleaseLocomotionController();
        _actionOwnerActive = false;
        _activeActionOwnerId = 0;
        _hasActionPoseThisTick = false;
        ClearActionLayer();
        _baseLayer = null;
        _actionLayer = null;
    }

    private void FadeOutActionLayer()
    {
        if (_actionLayerPhase != ActionLayerPhase.Playing)
            return; // Never restart an in-progress fade on each tick.
        if (!IsLive(_evaluatedActionState)
            || !IsLive(_actionLayer)
            || !LocomotionDataValidation.IsFinite(actionLocomotionBlendDuration)
            || actionLocomotionBlendDuration <= 0f)
        {
            ClearActionLayer();
            return;
        }

        // An Action can submit another sample and be cancelled before evaluation. Fade the pose
        // actually displayed, not that unseen sample (which can even belong to a different clip).
        _actionState = _actionLayer.Play(_evaluatedActionState);
        _actionStateClip = _actionState.Clip;
        _actionState.Speed = 0f;
        _actionState.TimeD = _evaluatedActionTime;
        _actionLayerPhase = ActionLayerPhase.FadingOut;
        _actionLayer.StartFade(0f, actionLocomotionBlendDuration);
    }

    private void ClearActionLayer()
    {
        if (IsLive(_actionLayer))
        {
            _actionLayer.CancelFade();
            _actionLayer.Stop();
        }

        _actionState = null;
        _actionStateClip = null;
        _actionLayerPhase = ActionLayerPhase.Inactive;
        _evaluatedActionState = null;
        _evaluatedActionTime = 0d;
    }

    private void ResolveDependencies()
    {
        if (actor == null)
            actor = GetComponent<Actor>();

        if (animancer == null)
            animancer = GetComponentInChildren<AnimancerComponent>();
    }

    private void EnsureLayers()
    {
        if (animancer == null)
            return;

        animancer.Layers.SetMinCount(ActionOverrideLayerIndex + 1);
        if (_baseLayer != null && _baseLayer != animancer.Layers[LocomotionBaseLayerIndex])
        {
            ReleaseLocomotionController();
            _actionState = null;
            _actionStateClip = null;
            _actionLayerPhase = ActionLayerPhase.Inactive;
            _evaluatedActionState = null;
            _evaluatedActionTime = 0d;
        }
        _baseLayer = animancer.Layers[LocomotionBaseLayerIndex];
        _actionLayer = animancer.Layers[ActionOverrideLayerIndex];
        if (_baseLayer != null && _baseLayer.Weight <= 0f)
            _baseLayer.StartFade(1f, 0f);
        if (_actionLayer != null && _actionState == null && _actionLayer.Weight > 0f)
            _actionLayer.Stop();
        EnsureLocomotionController();
    }

    private void ApplyManualUpdateMode()
    {
        if (animancer == null)
            return;

        if (!_hasPreviousUpdateMode)
        {
            _previousUpdateMode = animancer.Graph.UpdateMode;
            _hasPreviousUpdateMode = true;
        }

        if (animancer.Graph.UpdateMode != DirectorUpdateMode.Manual)
            animancer.Graph.UpdateMode = DirectorUpdateMode.Manual;
    }

    private void RestoreUpdateMode()
    {
        if (animancer == null || !_hasPreviousUpdateMode)
            return;

        // Graph's getter creates a new graph. Cleanup must not resurrect one after destruction.
        if (animancer.IsGraphInitialized)
            animancer.Graph.UpdateMode = _previousUpdateMode;

        _hasPreviousUpdateMode = false;
    }
}

public readonly struct ActorAnimationActionOwner
{
    internal ActorAnimationActionOwner(int id)
    {
        Id = id;
    }

    internal int Id { get; }
    public bool IsValid => Id != 0;
}
