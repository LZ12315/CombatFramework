#if UNITY_EDITOR
using UnityEngine;

public sealed partial class ActorLocomotion
{
    private const int DebugTraceTickCount = 120;
    private bool _debugTraceArmed;
    private int _debugAnimationTicksRemaining;
    private bool _debugTracePending;
    private LocomotionAnimatorParameters _debugParameters;
    private bool _debugTraceAccepted;

    [ContextMenu("Debug/Trace Next Turn or Release (120 Ticks)")]
    private void TraceNextAnimationTicks()
    {
        _debugTraceArmed = true;
        _debugAnimationTicksRemaining = 0;
        _debugTracePending = false;
    }

    private void TraceAnimationTick(in LocomotionMotionSnapshot snapshot,
        in LocomotionAnimatorParameters parameters, bool accepted)
    {
        if (_debugTraceArmed)
        {
            Vector3 source = Vector3.ProjectOnPlane(snapshot.VelocityBeforeMotion, snapshot.Motor.CharacterUp);
            Vector3 target = Vector3.ProjectOnPlane(snapshot.Intent.WorldMoveDirection, snapshot.Motor.CharacterUp);
            if (source.sqrMagnitude < 0.25f
                || (parameters.InputMagnitude > 0.01f && Vector3.Dot(source.normalized, target.normalized) > -0.5f))
                return;
            _debugTraceArmed = false;
            _debugAnimationTicksRemaining = DebugTraceTickCount;
        }
        if (_debugAnimationTicksRemaining <= 0) return;
        _debugParameters = parameters;
        _debugTraceAccepted = accepted;
        _debugTracePending = true;
    }

    internal void TraceEvaluatedAnimationTick(ActorAnimation animation)
    {
        if (!_debugTracePending) return;
        _debugTracePending = false;
        _debugAnimationTicksRemaining--;
        var p = _debugParameters;
        Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, this, "{0}",
            $"[Locomotion Trace] Actor '{name}', input={p.InputMagnitude:F3}, turnRate={p.TurnRate:F2}, "
            + $"local=({p.LocalInputX:F3}, {p.LocalInputZ:F3}), hSpeed={p.HorizontalSpeed:F3}, vSpeed={p.VerticalSpeed:F3}, "
            + $"grounded={p.IsGrounded}, strafe={p.IsStrafe}, accepted={_debugTraceAccepted}; "
            + animation.DescribeEvaluatedLocomotionLayers());
    }

    private void ClearDebugTrace()
    {
        _debugTraceArmed = false;
        _debugTracePending = false;
        _debugAnimationTicksRemaining = 0;
        _debugParameters = default;
    }
}
#endif
