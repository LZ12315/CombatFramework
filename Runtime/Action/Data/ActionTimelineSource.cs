#if UNITY_EDITOR
using System;
using UnityEngine;

/// <summary>Identifies a timeline by its owning asset and, for a sequence, a stable step ID.</summary>
[Serializable]
public sealed class ActionTimelineSource : IEquatable<ActionTimelineSource>
{
    [SerializeField] private ActionAsset _owner;
    [SerializeField] private string _stepId;

    public ActionAsset Owner => _owner;
    public string StepId => _stepId;
    public string DisplayName => _owner is ActionSequence sequence
        ? FindStep(sequence)?.name ?? "Missing Step" : _owner != null ? _owner.name : string.Empty;
    public ActionSegment Timeline => _owner is ActionSequence sequence
        ? FindStep(sequence)?.Segment : _owner != null ? _owner.Segment : null;

    public ActionTimelineSource(ActionAsset owner, string stepId = null)
    {
        _owner = owner;
        _stepId = stepId ?? string.Empty;
    }

    public string SerializedPath
    {
        get
        {
            if (_owner is not ActionSequence sequence) return "_actionTimeline";
            int index = FindIndex(sequence);
            return index < 0 ? null : $"_steps.Array.data[{index}].segment";
        }
    }

    private ActionSequenceStep FindStep(ActionSequence sequence)
    {
        int index = FindIndex(sequence);
        return index < 0 ? null : sequence.Steps[index];
    }

    private int FindIndex(ActionSequence sequence)
    {
        if (string.IsNullOrEmpty(_stepId)) return -1;
        for (int i = 0; i < sequence.Steps.Count; i++)
            if (sequence.Steps[i]?.Id == _stepId) return i;
        return -1;
    }

    public static implicit operator ActionTimelineSource(ActionAsset action) =>
        action != null ? new ActionTimelineSource(action) : null;

    public bool Equals(ActionTimelineSource other) => other is not null &&
        _owner == other._owner && _stepId == other._stepId;
    public override bool Equals(object obj) => obj is ActionTimelineSource other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(_owner, _stepId);
    public static bool operator ==(ActionTimelineSource left, ActionTimelineSource right) =>
        ReferenceEquals(left, right) || (left is not null && left.Equals(right));
    public static bool operator !=(ActionTimelineSource left, ActionTimelineSource right) => !(left == right);
}
#endif
