using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class ActionSequenceStep
{
    [SerializeField, HideInInspector] private string _id = Guid.NewGuid().ToString("N");
    public string name = "Step";
    public ActionSegment segment = new ActionSegment();
    public string Id => _id;
    public bool loop;
    public bool allowEarlyAdvance;
    [SerializeReference, Tooltip("All conditions must be met in the same fixed decision to advance early.")]
    public List<ActionCondition> advanceConditions = new();

    public ActionSegment Segment => segment;
    public bool Loop => loop;

    internal bool CheckAdvanceConditions(Actor actor, ActionContext context) => allowEarlyAdvance
        && advanceConditions is { Count: > 0 } && ActionCondition.CheckGameplay(advanceConditions, actor, context, out _);

    internal string ConfigurationError(bool finalStep)
    {
        if (segment == null) return "Missing step data.";
        if (!allowEarlyAdvance) return loop && !finalStep ? "A looping step needs an advance condition." : null;
        if (advanceConditions == null || advanceConditions.Count == 0) return "Add at least one advance condition.";
        return ActionCondition.ValidGameplay(advanceConditions, out int index) ? null : $"Choose a valid advance condition in row {index + 1}.";
    }
}

[CreateAssetMenu(fileName = "ActionSequence", menuName = "CombatSample/Action/Action Sequence", order = 101)]
public sealed class ActionSequence : ActionAsset
{
    [SerializeField] private List<ActionSequenceStep> _steps = new List<ActionSequenceStep>();
    public IReadOnlyList<ActionSequenceStep> Steps => _steps;
    public override ActionSegment Segment => null;
#if UNITY_EDITOR
    internal List<ActionSequenceStep> EditorSteps => _steps;
#endif

    public bool TryValidate(out string error)
    {
        if (_steps == null || _steps.Count == 0)
        {
            error = "An action sequence needs at least one step.";
            return false;
        }
        for (int i = 0; i < _steps.Count; i++)
        {
            string problem = _steps[i] == null ? "Missing step." : _steps[i].ConfigurationError(i == _steps.Count - 1);
            if (problem == null) continue;
            error = $"Step {i + 1}: {problem}";
            return false;
        }
        error = null;
        return true;
    }
}
