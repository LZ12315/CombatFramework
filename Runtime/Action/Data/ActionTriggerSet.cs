using System;
using System.Collections.Generic;
using CombatSample.Tags;
using UnityEngine;

[Serializable]
public struct ActionTriggerRule
{
    public ActionSourceKind sourceKind;
    public ActionAsset sourceAction;
    public TagReference eventTag;
    public ActionAsset targetAction;

    internal string ConfigurationError()
    {
        string error = ActionSourceValidation.Error(sourceKind, sourceAction);
        if (error != null) return error;
        if (targetAction == null) return "Assign a target Action.";
        return eventTag?.GetTag() == null ? "Choose a valid event tag." : null;
    }
}

[CreateAssetMenu(fileName = "ActionTriggerSet", menuName = "CombatSample/Action/Action Trigger Set", order = 102)]
public sealed class ActionTriggerSet : ScriptableObject
{
    [SerializeField] private List<ActionTriggerRule> _rules = new();
    public IReadOnlyList<ActionTriggerRule> Rules => _rules;
#if UNITY_EDITOR
    internal List<ActionTriggerRule> EditorRules => _rules;
#endif
}
