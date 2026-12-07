using System;
using System.Collections.Generic;
using CombatSample.Serialization;
using CombatSample.Tags;
using UnityEngine;

[Serializable]
public sealed class CombatReactionRule
{
    public TagReference reactionTag = new TagReference();
    [SerializeReference, SubclassSelector] public List<ActionCondition> conditions = new List<ActionCondition>();
    public ActionAsset targetAction;

    internal bool Matches(Actor actor, Tag incomingTag, ActionContext context)
    {
        if (incomingTag == null) return false;
        if (reactionTag != null && !reactionTag.IsEmpty &&
            (!(reactionTag.GetTag() is Tag ruleTag) || !incomingTag.Matches(ruleTag))) return false;
        return ActionCondition.CheckGameplay(conditions, actor, context, out _);
    }

    internal string ConfigurationError()
    {
        if (targetAction == null) return "Assign a target Action.";
        if (reactionTag != null && !reactionTag.IsEmpty && reactionTag.GetTag() == null)
            return "Choose a valid reaction tag or leave it empty for Any.";
        return ActionCondition.ValidGameplay(conditions, out int index)
            ? null : $"Condition[{index}] is incomplete or invalid.";
    }
}

[CreateAssetMenu(fileName = "CombatReactionSet", menuName = "CombatSample/Combat/Combat Reaction Set")]
public sealed class CombatReactionSet : ScriptableObject
{
    [SerializeField] private List<CombatReactionRule> _rules = new List<CombatReactionRule>();
    public IReadOnlyList<CombatReactionRule> Rules => _rules;
#if UNITY_EDITOR
    internal List<CombatReactionRule> EditorRules => _rules;
#endif

    private void OnEnable() => _rules ??= new List<CombatReactionRule>();
    private void OnValidate() => _rules ??= new List<CombatReactionRule>();

    public bool TryResolve(Actor actor, Tag reactionTag, ActionContext context, out ActionAsset targetAction)
    {
        if (_rules != null)
            foreach (var rule in _rules)
                if (rule != null && rule.targetAction != null && rule.Matches(actor, reactionTag, context))
                {
                    targetAction = rule.targetAction;
                    return true;
                }
        targetAction = null;
        return false;
    }
}
