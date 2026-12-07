using CombatSample.Tags;
using CombatSample.Tags.GameObjects;
using UnityEngine;

public class Actor : MonoBehaviour
{
    private ActorSimulationRuntime _simulationRuntime;

    #region === 组件引用 ===

    public ActorMotor actorMotor;
    [UnityEngine.Serialization.FormerlySerializedAs("actionManager")]
    public ActorActionController actionController;
    public ActorAnimation actorAnimation;
    public ActorLocomotion actorLocomotion;
    [UnityEngine.Serialization.FormerlySerializedAs("combater")]
    public ActorVitals vitals;
    public PlayerActorController playerController;

    internal ActorHitBoxRuntime HitBoxes => _simulationRuntime?.HitBoxes;
    internal ActionEffectBuffer ActionEffects => _simulationRuntime?.ActionEffects;
    // Runtime-only view, published by the local player at the fixed input boundary.
    internal PlayerInputBuffer PlayerInput { get; set; }
    internal PlayerInputDirections PlayerInputDirections { get; set; }
    internal PlayerInputController PlayerInputSource { get; set; }
    internal bool HasPlayerControl => PlayerInputSource != null && PlayerInputSource.IsControlledActor(this);

    [Header("Camera")]
    [Tooltip("相机观察该 Actor 时使用的目标点。玩家通常指向 CameraPivot；敌人可指向胸口/锁定点。未配置时回退到 Actor Transform。")]
    [SerializeField] private Transform cameraTarget;
    public Transform CameraTarget => cameraTarget != null ? cameraTarget : transform;

    #endregion

    #region === 标签容器 ===

    public TagContainer persistentTags;
    public TagContainer transientTags;

    // Backward-compatible alias while the project migrates to dual containers.
    public TagContainer tagContainer => persistentTags;

    #endregion

    private void Awake()
    {
        actorMotor = actorMotor != null ? actorMotor : GetComponent<ActorMotor>();
        actionController = actionController != null ? actionController : GetComponent<ActorActionController>();
        actorAnimation = actorAnimation != null ? actorAnimation : GetComponent<ActorAnimation>();
        actorLocomotion = actorLocomotion != null ? actorLocomotion : GetComponent<ActorLocomotion>();
        vitals = vitals != null ? vitals : GetComponent<ActorVitals>();
        playerController = playerController != null ? playerController : GetComponent<PlayerActorController>();
        if (actorAnimation == null && GetComponentInChildren<Animator>() != null)
            actorAnimation = gameObject.AddComponent<ActorAnimation>();
        actorAnimation?.Bind(this);
        actorLocomotion?.Bind(this);
        EnsureSimulationRuntime();

        if (cameraTarget == null)
            cameraTarget = transform.Find("CameraPivot");

        persistentTags = gameObject.GetTagContainer();
        transientTags = new TagContainer();
    }

    private void OnEnable()
    {
        EnsureSimulationRuntime();
        CombatSimulationDriver.RegisterActor(_simulationRuntime);
    }

    private void OnDisable()
    {
        PlayerInput?.ResetPreservingHeldButtons();
        PlayerInput = null;
        PlayerInputDirections = null;
        PlayerInputSource = null;
        if (_simulationRuntime != null)
        {
            _simulationRuntime.CancelFrame();
            CombatSimulationDriver.UnregisterActor(_simulationRuntime);
        }

        if (actionController != null) actionController.DisableActor();
    }

    private void OnDestroy()
    {
        if (_simulationRuntime != null)
            CombatSimulationDriver.UnregisterActor(_simulationRuntime);
    }

    private void EnsureSimulationRuntime()
    {
        if (_simulationRuntime == null)
            _simulationRuntime = new ActorSimulationRuntime(this);
    }

    public TagContainer GetTagContainer(ActorTagContainerType containerType)
    {
        return containerType == ActorTagContainerType.Persistent ? persistentTags : transientTags;
    }

    public void AddTag(Tag tag, ActorTagContainerType containerType)
    {
        if (tag == null) return;
        GetTagContainer(containerType)?.AddTag(tag);
    }

    public bool RemoveTag(Tag tag, ActorTagContainerType containerType)
    {
        if (tag == null) return false;
        return GetTagContainer(containerType)?.RemoveTag(tag) ?? false;
    }

    public bool HasTag(Tag tag, ActorTagContainerType containerType, ActorTagMatchMode matchMode)
    {
        if (tag == null) return false;

        var container = GetTagContainer(containerType);
        if (container == null) return false;

        if (matchMode == ActorTagMatchMode.Fuzzy)
            return container.HasTag(tag);

        return container.HasTag(tag) && container.IsLeafTagInContainer(tag);
    }

    public void ClearTransientTags()
    {
        transientTags?.ClearTags();
    }
}
