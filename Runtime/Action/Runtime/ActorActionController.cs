using System;
using System.Collections.Generic;
using CombatSample.Tags;
using UnityEngine;

public enum ActionEndReason { Completed, Replaced, Stopped, Disabled, Failed }

[DisallowMultipleComponent, RequireComponent(typeof(Actor))]
public sealed partial class ActorActionController : MonoBehaviour
{
    private const string LandedEventTagName = "Event.Motion.Landed";

    [SerializeField] private Actor _actor;
    [SerializeField] private ActionTriggerSet _triggers;
    private ActorMotor _motor;
    private PlayerActionController _player;
    private List<Candidate> _pending = new();
    private List<Candidate> _deciding = new();
    private readonly List<Candidate> _eligible = new();
    private bool _isDeciding, _aborted;
    private ulong _revision;
    private ActionInstance _completedSource;

    public ActionAsset CurrentActionAsset => CurrentAction?.Config;
    public ActionTriggerSet TriggerSet => _triggers;

    public sealed class ActionRequest
    {
        private readonly ActorActionController _owner;
        private Action<bool> _callback;
        private bool _starting, _resolved;
        internal ActionRequest(ActorActionController owner, Action<bool> callback)
        { _owner = owner; _callback = callback; }
        public bool IsPending => !_starting && !_resolved;
        public bool IsResolved => _resolved;
        public bool Succeeded { get; private set; }
        public ActionInstance StartedAction { get; private set; }
        public bool Cancel()
        {
            if (!IsPending) return false;
            _owner._pending.RemoveAll(candidate => candidate.Request == this);
            Complete(false);
            return true;
        }
        internal void Begin() => _starting = true;
        internal void Complete(bool started, ActionInstance startedAction = null)
        {
            if (_resolved) return;
            _resolved = true;
            Succeeded = started;
            StartedAction = started ? startedAction : null;
            var callback = _callback;
            _callback = null;
            try { callback?.Invoke(started); }
            catch (Exception ex) { Debug.LogException(ex, _owner); }
        }
    }

    private struct Candidate
    {
        public ActionAsset Target;
        public ActionContext Context;
        public ActionRequest Request;
        public PlayerActionBindingMatch? Input;
        public bool Automatic;
        public ulong? Revision;
        public ActionInstance Source;
    }

    private void OnEnable()
    {
        _actor = _actor != null ? _actor : GetComponent<Actor>();
        _player = _player != null ? _player : GetComponent<PlayerActionController>();
        _motor = _actor != null && _actor.actorMotor != null ? _actor.actorMotor : GetComponent<ActorMotor>();
        if (_motor != null) _motor.OnLanded += OnLanded;
    }

    private void OnDisable()
    {
        if (_motor != null) _motor.OnLanded -= OnLanded;
        DisableActor();
    }

    internal void DisableActor()
    {
        InvalidateSource();
        AbortQueuedActionRequests();
        StopPlayback(ActionEndReason.Disabled);
        ClearExternalSpeedModifiers();
    }

    private void InvalidateSource()
    {
        unchecked { ++_revision; }
        _completedSource = null;
    }

    public ActionRequest RequestAction(ActionAsset target, ActionContext context, Action<bool> onResolved = null)
    {
        var request = new ActionRequest(this, onResolved);
        if (_actor == null) _actor = GetComponent<Actor>();
        if (!isActiveAndEnabled || _actor == null || !_actor.isActiveAndEnabled || target == null)
            request.Complete(false);
        else
            _pending.Add(new Candidate { Target = target, Context = context, Request = request });
        return request;
    }

    private void OnLanded() => SendEvent(Tag.GetTagFromFullName(LandedEventTagName), ActionContext.ForSelf(_actor));

    public void SendEvent(Tag tag, ActionContext context)
    {
        if (tag != null && isActiveAndEnabled && _actor != null && _actor.isActiveAndEnabled)
            QueueEventRules(CurrentAction, tag, context);
    }

    private void QueueEventRules(ActionInstance source, Tag tag, ActionContext context)
    {
        if (_triggers == null) return;
        foreach (var rule in _triggers.Rules)
        {
            if (rule.targetAction == null || rule.eventTag?.GetTag()?.Id != tag.Id) continue;
            switch (rule.sourceKind)
            {
                case ActionSourceKind.Neutral when source == null:
                case ActionSourceKind.Action when source != null && source.Config == rule.sourceAction:
                case ActionSourceKind.Any:
                    _pending.Add(new Candidate {
                        Target = rule.targetAction, Context = context, Automatic = true, Source = source,
                        Revision = rule.sourceKind == ActionSourceKind.Any ? (ulong?)null : _revision
                    });
                    break;
            }
        }
    }

    // Only the fixed decision produces player candidates. Lifecycle callbacks enqueue into _pending.
    internal void CollectPlayerBinding(ActionAsset target, ActionContext context, PlayerActionBindingMatch input)
    {
        _deciding.Add(new Candidate { Target = target, Context = context, Input = input, Source = CurrentAction, Revision = _revision });
    }

    private bool IsCurrent(in Candidate candidate)
    {
        if (candidate.Request != null && !candidate.Request.IsPending) return false;
        if (candidate.Input.HasValue && !candidate.Input.Value.IsCurrent) return false;
        if (!candidate.Revision.HasValue) return true;
        if (candidate.Revision != _revision) return false;
        return ReferenceEquals(CurrentAction, candidate.Source) ||
            (candidate.Automatic && CurrentAction == null && ReferenceEquals(candidate.Source, _completedSource));
    }

    internal void DecideAction()
    {
        if (_isDeciding) return;
        if (_actor == null) _actor = GetComponent<Actor>();
        if (!isActiveAndEnabled || !_actor.isActiveAndEnabled) { AbortQueuedActionRequests(); return; }
        _isDeciding = true;
        _aborted = false;
        (_pending, _deciding) = (_deciding, _pending);
        try
        {
            var source = CurrentAction;
            if (_actor.HasPlayerControl)
            {
                if (_player == null) _player = GetComponent<PlayerActionController>();
                if (_player != null && _player.isActiveAndEnabled) _player.Collect(_actor, this);
            }
            bool canReturn = HasLocomotionPermission(source);
            for (int i = 0; !_aborted && i < _deciding.Count; i++)
            {
                var candidate = _deciding[i];
                if (!IsCurrent(candidate) || candidate.Target == null) continue;
                if (!candidate.Automatic && source != null && !HasCancelPermission(source, candidate)) continue;
                if (candidate.Target.CheckEntry(_actor, candidate.Context)) _eligible.Add(candidate);
            }

            Candidate? winner = null;
            foreach (var candidate in _eligible)
            {
                if (!IsCurrent(candidate)) continue;
                if (!winner.HasValue || HigherPriority(candidate.Target, winner.Value.Target)) winner = candidate;
            }
            ActionRequest startedRequest = null;
            ActionInstance startedAction = null;
            if (!_aborted && ReferenceEquals(CurrentAction, source))
            {
                if (winner.HasValue)
                {
                    var chosen = winner.Value;
                    chosen.Request?.Begin();
                    if (TryBeginAction(chosen.Target, chosen.Context, out startedAction, out string reason))
                    {
                        chosen.Input?.TryConsume();
                        startedRequest = chosen.Request;
                    }
                    else Debug.LogWarning(reason, this);
                }
                else if (canReturn) StopAction();

                if (!_aborted && source?.Config is ActionSequence && ReferenceEquals(CurrentAction, source))
                    DecideSequenceStep(source);
            }
            foreach (var candidate in _deciding)
            {
                bool won = candidate.Request != null && candidate.Request == startedRequest;
                candidate.Request?.Complete(won, won ? startedAction : null);
            }
        }
        catch { AbortQueuedActionRequests(); throw; }
        finally { _eligible.Clear(); _deciding.Clear(); _isDeciding = false; }
    }

    private static bool HigherPriority(ActionAsset action, ActionAsset other) =>
        (int)action.PriorityLayer > (int)other.PriorityLayer ||
        (action.PriorityLayer == other.PriorityLayer && action.PriorityValue > other.PriorityValue);

    private bool HasCancelPermission(ActionInstance source, Candidate candidate)
    {
        if (!source.IsFinalStep) return false;
        foreach (var rule in source.Config.CancelRules)
            if (rule != null && rule.window.ContainsFrame(CurrentFrame, TotalFrames) && rule.MatchesTarget(candidate.Target)
                && rule.CheckConditions(_actor, candidate.Context)) return true;
        return false;
    }

    private bool HasLocomotionPermission(ActionInstance source)
    {
        if (source == null || !source.IsFinalStep || _actor.actorLocomotion == null || !_actor.actorLocomotion.isActiveAndEnabled ||
            !_actor.actorLocomotion.TryGetControlIntent(out var intent) || !LocomotionDataValidation.IsFinite(intent.MoveStrength) ||
            !LocomotionDataValidation.IsValidPlanarDirection(intent.WorldMoveDirection)) return false;
        foreach (var rule in source.Config.CancelRules)
        {
            if (rule == null || rule.targetKind != CancelTargetKind.Locomotion || !rule.window.ContainsFrame(CurrentFrame, TotalFrames)) continue;
            float threshold = rule.locomotionIntentThreshold;
            if (threshold >= 0f && threshold <= 1f && intent.MoveStrength > threshold &&
                rule.CheckConditions(_actor, source.Context)) return true;
        }
        return false;
    }

    internal void AbortQueuedActionRequests()
    {
        _aborted = true;
        var queued = _pending.ToArray();
        _pending.Clear();
        foreach (var candidate in queued) candidate.Request?.Complete(false);
        foreach (var candidate in _deciding)
            if (candidate.Request?.IsPending == true) candidate.Request.Complete(false);
    }
}
