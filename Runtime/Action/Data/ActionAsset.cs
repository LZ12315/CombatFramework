using UnityEngine;
using UnityEngine.Serialization;
using System;
using System.Collections.Generic;
using CombatSample.Serialization;
using CombatSample.Tags;

public class ActionAsset : ScriptableObject, ISerializationCallbackReceiver
{
    [Header("Action Authoring")]
    // Keep the serialized path so existing inline timelines load directly.
    [SerializeField, HideInInspector]
    private ActionSegment _actionTimeline = new ActionSegment();

    [Header("Priority")]
    [FormerlySerializedAs("_priority")]
    [SerializeField, Tooltip("Coarse tier: pick the highest layer first.")]
    private Enums.ActionPriority _priorityLayer = Enums.ActionPriority.Normal;

    [SerializeField, Tooltip("Within the same layer, higher wins.")]
    private int _priorityValue;

    [SerializeField, Tooltip("当此 Action 正在播放时，允许在帧窗口内取消到的目标。替代旧的 Branches 列表。")]
    private List<CancelRule> _cancelRules = new List<CancelRule>();

    [SerializeField, Tooltip("此 Action 播放期间写入 Actor Transient TagContainer 的 Tag。CancelRule.AnyWithTag 会据此与规则 Tag 做 Tag.Matches（含层级）匹配。")]
    private List<TagReference> _selfTags = new List<TagReference>();

    [SerializeField] private ActionMotionPolicy _motionPolicy = new ActionMotionPolicy();
    public ActionMotionPolicy MotionPolicy => _motionPolicy;

    [Header("Settings")]
    [SerializeField, Tooltip("Loop this action")]
    private bool isLoop = false;

    // Keep the serialized name so existing conditions and managed-reference IDs survive the rename.
    [SerializeReference, SubclassSelector, Tooltip("Gameplay requirements for all action requests. Configure player input on a player binding.")]
    private List<ActionCondition> _entryConditions = new List<ActionCondition>();

    [NonSerialized] private bool _reportedInvalidEntry;

    #region 属性封装
    public virtual ActionSegment Segment => _actionTimeline;
    public ActionSegment Timeline => Segment;

    public Enums.ActionPriority PriorityLayer => _priorityLayer;
    public int PriorityValue => _priorityValue;
    public IReadOnlyList<CancelRule> CancelRules => _cancelRules;
#if UNITY_EDITOR
    internal List<CancelRule> EditorCancelRules => _cancelRules;
    internal List<ActionCondition> EditorRequirements => _entryConditions;
#endif
    public IReadOnlyList<TagReference> SelfTags => _selfTags;

    public bool IsLoop { get => isLoop; }

    public IReadOnlyList<ActionCondition> Requirements => _entryConditions;

    #endregion

    #region 公共接口

    internal ActionInstance CreateActionInstance()
    {
        return new ActionInstance(this);
    }

    /// <summary>Read-only requirement check. Empty means no additional restriction.</summary>
    public bool CheckEntry(Actor actor) => CheckEntry(actor, ActionContext.ForSelf(actor));

    public bool CheckEntry(Actor actor, ActionContext context)
    {
        bool allowed = ActionCondition.CheckGameplay(_entryConditions, actor, context, out int index);
        if (index >= 0 && !_reportedInvalidEntry)
            Debug.LogWarning($"[Action] '{name}' requirement[{index}] is incomplete or invalid. This condition set is rejected.", this);
        _reportedInvalidEntry = index >= 0;
        return allowed;
    }
    #endregion

    #region 生命周期和序列化

    private void OnEnable()
    {
        EnsureLists();
        EnsureActionTimeline();
    }

    private void OnValidate()
    {
        EnsureLists();
        EnsureActionTimeline();
    }

    public void OnBeforeSerialize()
    {
        EnsureActionTimeline();
    }

    public void OnAfterDeserialize()
    {
        EnsureLists();
        EnsureActionTimeline();
    }

    private void EnsureLists()
    {
        _motionPolicy ??= new ActionMotionPolicy();
        if (_entryConditions == null)
            _entryConditions = new List<ActionCondition>();
        if (_cancelRules == null)
            _cancelRules = new List<CancelRule>();
        if (_selfTags == null)
            _selfTags = new List<TagReference>();
    }

    private void EnsureActionTimeline()
    {
        if (_actionTimeline == null)
            _actionTimeline = new ActionSegment();
    }

    #endregion
}
