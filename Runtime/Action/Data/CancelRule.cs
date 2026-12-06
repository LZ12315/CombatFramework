using System;
using System.Collections.Generic;
using CombatSample.Serialization;
using CombatSample.Tags;
using UnityEngine;

/// <summary>
/// 取消规则的目标类型。
/// </summary>
public enum CancelTargetKind
{
    /// <summary>指向某个具体的 ActionAsset。</summary>
    SpecificAction = 0,

    /// <summary>按请求目标的 SelfTags 与规则 Tag 做层级匹配。</summary>
    AnyWithTag = 1,

    /// <summary>接受任意普通请求目标。</summary>
    Any = 2,

    /// <summary>结束当前 Action，释放覆盖并交回 ActorLocomotion。</summary>
    Locomotion = 3,
}

/// <summary>
/// 在指定帧窗口内审核普通请求的目标与共享玩法条件。Locomotion 规则审核当前移动意图。
/// </summary>
[Serializable]
public class CancelRule
{
    [Tooltip("SpecificAction 指定 Action；AnyWithTag 匹配 Action 的 SelfTags；Any 允许任意请求目标；Locomotion 结束当前 Action 并交回基础移动。")]
    public CancelTargetKind targetKind = CancelTargetKind.SpecificAction;

    [Tooltip("仅 targetKind = SpecificAction 时使用。")]
    public ActionAsset specificTarget;

    [Tooltip("仅 targetKind = AnyWithTag 时使用。与目标 Action 的 SelfTags 做 Tag.Matches（含层级）。")]
    public TagReference targetTag;

    [Range(0f, 1f), Tooltip("仅 targetKind = Locomotion 时使用。当前 Tick 的移动意图强度 MoveStrength 严格大于此阈值，且有有效水平移动方向时，允许返回 Locomotion。")]
    public float locomotionIntentThreshold = 0.01f;

    [Tooltip("允许取消的帧窗口。可通过 FrameAnchor 锚点选择从头开始/到结尾，无需手动查帧数。")]
    public CancelWindow window = CancelWindow.FullRange;

    [SerializeReference, SubclassSelector, Tooltip("Additional conditions for this cancellation route. All must pass; empty means window and target matching are sufficient.")]
    public List<ActionCondition> conditions = new List<ActionCondition>();

    [NonSerialized] private bool _reportedInvalidCondition;

    internal bool CheckConditions(Actor actor, ActionContext context)
    {
        bool allowed = ActionCondition.CheckGameplay(conditions, actor, context, out int index);
        if (index >= 0 && !_reportedInvalidCondition)
            Debug.LogWarning($"[Action] '{actor.actionController?.CurrentActionAsset?.name}' cancel condition[{index}] is incomplete or invalid.", actor);
        _reportedInvalidCondition = index >= 0;
        return allowed;
    }

    internal bool MatchesTarget(ActionAsset action)
    {
        if (action == null)
            return false;

        switch (targetKind)
        {
            case CancelTargetKind.SpecificAction:
                return specificTarget == action;
            case CancelTargetKind.AnyWithTag:
                return HasMatchingSelfTag(action);
            case CancelTargetKind.Any:
                return true;
            case CancelTargetKind.Locomotion:
                return false;
            default:
                return false;
        }
    }

    private bool HasMatchingSelfTag(ActionAsset action)
    {
        if (targetTag == null)
            return false;

        Tag ruleTag = targetTag.GetTag();
        if (ruleTag == null)
            return false;

        var selfTags = action.SelfTags;
        if (selfTags == null)
            return false;

        for (int i = 0; i < selfTags.Count; i++)
        {
            var selfRef = selfTags[i];
            if (selfRef == null)
                continue;
            Tag selfTag = selfRef.GetTag();
            if (selfTag != null && selfTag.Matches(ruleTag))
                return true;
        }

        return false;
    }
}
