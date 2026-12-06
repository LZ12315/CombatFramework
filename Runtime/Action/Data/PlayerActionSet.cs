using System;
using System.Collections.Generic;
using UnityEngine;

public enum ActionSourceKind { Neutral, Any, Action }

[Serializable]
public sealed class PlayerActionBinding
{
    [SerializeField, HideInInspector] private string _id = Guid.NewGuid().ToString("N");
    public string Id => _id;
    public ActionSourceKind sourceKind;
    public ActionAsset sourceAction;
    public ActionAsset targetAction;
    public PlayerActionInput input = new();
    [SerializeReference] public List<ActionCondition> conditions = new();

#if UNITY_EDITOR
    // Stable visual endpoints are needed even when two referenced Action assets disappear.
    [SerializeField, HideInInspector] internal string sourceNodeId, targetNodeId;
    internal void SetAuthoringId(string id) => _id = id;
#endif

    internal string ConfigurationError() => BindingError() ?? input.ConfigurationError();

    // Check everything except the command itself (the matcher validates that when evaluating).
    private string BindingError()
    {
        string error = ActionSourceValidation.Error(sourceKind, sourceAction);
        if (error != null) return error;
        if (targetAction == null) return "Assign a target Action.";
        if (input == null) return "Missing Input configuration.";
        if (!ActionCondition.ValidGameplay(conditions, out int invalid))
            return $"Invalid condition {invalid + 1}.";
        return input.IsEmpty && (conditions == null || conditions.Count == 0) ? "Configure Input or at least one gameplay condition." : null;
    }

    // Read-only candidate construction; never starts an Action or bypasses shared cancel/entry checks.
    internal bool TryMatch(Actor actor, ActionAsset current, ActionContext context, out PlayerActionBindingMatch match)
    {
        match = default;
        if (actor == null || !actor.HasPlayerControl || !MatchesSource(current) || BindingError() != null
            || !PlayerActionInputMatcher.TryMatch(input, actor.PlayerInput, actor.PlayerInputDirections, out var receipt)) return false;
        for (int i = 0; conditions != null && i < conditions.Count; i++)
            if (!conditions[i].Check(actor, context)) return false;
        var candidate = new PlayerActionBindingMatch(actor, receipt);
        if (!candidate.IsCurrent) return false;
        match = candidate;
        return true;
    }

    private bool MatchesSource(ActionAsset current) => sourceKind switch
    {
        ActionSourceKind.Any => true,
        ActionSourceKind.Neutral => current == null,
        ActionSourceKind.Action => current != null && current == sourceAction,
        _ => false,
    };
}

// Control is checked independently of the number of matched edges, including across start callbacks.
internal readonly struct PlayerActionBindingMatch
{
    private readonly Actor _actor;
    private readonly PlayerInputMatch _input;
    internal PlayerActionBindingMatch(Actor actor, PlayerInputMatch input) { _actor = actor; _input = input; }
    public bool IsCurrent => _actor != null && _actor.HasPlayerControl && _input.IsCurrentFor(_actor.PlayerInput);
    public bool TryConsume() => _actor != null && _actor.HasPlayerControl && _input.TryConsume(_actor.PlayerInput);
}

internal static class ActionSourceValidation
{
    internal static string Error(ActionSourceKind kind, ActionAsset action) => kind switch
    {
        ActionSourceKind.Action => action == null ? "Assign a source Action." : null,
        ActionSourceKind.Neutral or ActionSourceKind.Any => null, // inactive reference has no meaning
        _ => "Unknown source kind.",
    };
}

[CreateAssetMenu(fileName = "PlayerActionSet", menuName = "CombatSample/Action/Player Action Set", order = 103)]
public sealed class PlayerActionSet : ScriptableObject
{
    [SerializeField] private List<PlayerActionBinding> _bindings = new();
    public IReadOnlyList<PlayerActionBinding> Bindings => _bindings;

#if UNITY_EDITOR
    // Editor-only. Runtime source/target references and binding order remain authoritative.
    [Serializable] internal sealed class NodeLayout
    {
        public string id;
        public ActionSourceKind kind;
        public ActionAsset action;
        public Vector2 position;
    }
    [SerializeField, HideInInspector] private List<NodeLayout> _layout = new();
    internal List<NodeLayout> EditorLayout => _layout;
    internal List<PlayerActionBinding> EditorBindings => _bindings;

    internal IEnumerable<string> ValidateBindings()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < _bindings.Count; i++)
        {
            var binding = _bindings[i];
            if (binding == null) { yield return $"Binding {i + 1}: missing entry."; continue; }
            if (string.IsNullOrWhiteSpace(binding.Id) || !seen.Add(binding.Id))
                yield return $"Binding {i + 1}: missing or duplicate binding ID.";
            string error = binding.ConfigurationError();
            if (error != null) yield return $"Binding {i + 1}: {error}";
        }
    }
#endif
}
