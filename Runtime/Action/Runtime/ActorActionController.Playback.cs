using System;
using UnityEngine;

public sealed partial class ActorActionController
{
    private ActionRuntimePlaybackSession _session;
    private ActionRuntimePlaybackSession _fixedTickSession;
    private bool _isFinalizingAction;
    private bool _isPaused;

    /// <summary>
    /// 当前 Action 自己的基础播放速度（[0, 1]）。临时慢速效果不应写入这里。
    /// </summary>
    private double _baseSpeed = 1.0;

    private readonly SpeedModifierStack _externalSpeedModifiers = new();

    /// <summary>
    /// 当前最终播放速度（收敛在固定步长支持的 [0, 1] 区间内）。实际播放载体会被防御性同步到这个值。
    /// </summary>
    public double PlaybackSpeed => SanitizeSpeed(_baseSpeed * _externalSpeedModifiers.Value);

    public bool IsPaused => _isPaused;

    /// <summary>
    /// 当前 Action 基础速度（[0, 1]），不含外部临时修正。
    /// </summary>
    public double BaseSpeed => _baseSpeed;

    /// <summary>
    /// 外部临时速度倍率。
    /// </summary>
    public float ExternalSpeedScale => _externalSpeedModifiers.Value;

    public ActionInstance CurrentAction { get; private set; }

    /// <summary>
    /// 当前动作已播放到第几帧（从 0 开始）。无当前动作或已 Stop 时归零。
    /// <para>供 <see cref="ActorActionController"/> 判定 <see cref="CancelWindow"/> 是否命中使用。</para>
    /// </summary>
    public int CurrentFrame { get; private set; }

    /// <summary>
    /// 当前动作的帧率。无当前动作时为 0。
    /// </summary>
    public int CurrentFrameRate { get; private set; }

    /// <summary>
    /// 当前动作的总帧数。供 <see cref="CancelWindow"/> 解析 <see cref="FrameAnchor.End"/> 锚点使用。
    /// 无当前动作时为 0。
    /// </summary>
    public int TotalFrames { get; private set; }

    /// <summary>动作会话成功启动并同步播放状态后触发。启动失败和 Loop 内部重播不触发；仅供观察，不应在回调中切换动作。</summary>
    public event Action<ActionInstance> OnActionStarted;
    public event Action<ActionInstance, ActionEndReason> OnActionEnded;

    /// <summary>
    /// 立即同步停止当前动作（不等待下一次固定步长仲裁）。
    /// 若希望参与正常优先级与取消窗口仲裁，请改用 <see cref="RequestAction"/> 或 <see cref="SendEvent"/>。
    /// </summary>
    public void StopAction()
    {
        InvalidateSource();
        StopPlayback(ActionEndReason.Stopped);
    }

    private void StopPlayback(ActionEndReason reason)
    {
        var action = CurrentAction;
        if (action == null) { _isPaused = false; return; }
        var session = _session;
        SafeStopSession(session);
        EndInstance(action, session, reason);
    }

    internal bool TryBeginAction(ActionAsset actionAsset, ActionContext context, out string failureReason) =>
        TryBeginAction(actionAsset, context, out _, out failureReason);

    internal bool TryBeginAction(
        ActionAsset actionAsset,
        ActionContext context,
        out ActionInstance startedAction,
        out string failureReason)
    {
        startedAction = null;
        if (!TryValidateActionAsset(actionAsset, out failureReason)) return false;
        InvalidateSource();
        StopPlayback(ActionEndReason.Replaced);
        if (_actor == null) _actor = GetComponent<Actor>();
        if (!isActiveAndEnabled || !_actor.isActiveAndEnabled || CurrentAction != null)
        {
            failureReason = "Actor can no longer start the requested action.";
            return false;
        }
        _isPaused = false;
        var action = actionAsset.CreateActionInstance();
        CurrentAction = action;
        ActionRuntimePlaybackSession session = null;
        try
        {
            action.OnEnter(_actor, context);
            session = new ActionRuntimePlaybackSession(action, _actor, context);
            BindSession(session);
            session.SetSpeed(PlaybackSpeed);
            session.Start();
            SyncPublicPlaybackState();
        }
        catch (Exception exception)
        {
            failureReason = $"Action '{actionAsset.name}' failed to start: {exception.Message}";
            SafeStopSession(session);
            FinalizeCurrentAction(action, session);
            return false;
        }
        startedAction = action;
        NotifyActionObservers(OnActionStarted, action);
        return true;
    }

    private void EndInstance(ActionInstance action, ActionRuntimePlaybackSession session, ActionEndReason reason)
    {
        if (action != CurrentAction || _isFinalizingAction) return;
        FinalizeCurrentAction(action, session);
        if (reason == ActionEndReason.Completed)
            _completedSource = action; // Keep events already received on the final frame eligible.
        else InvalidateSource();
        var observers = OnActionEnded;
        if (observers == null) return;
        foreach (Action<ActionInstance, ActionEndReason> observer in observers.GetInvocationList())
        {
            try { observer(action, reason); }
            catch (Exception ex) { Debug.LogException(ex, this); }
        }
    }

    private void NotifyActionObservers(Action<ActionInstance> observers, ActionInstance action)
    {
        if (observers == null)
            return;

        // A subscriber cannot invalidate an already committed lifecycle transition
        // or prevent remaining subscribers from receiving the same notification.
        foreach (Action<ActionInstance> observer in observers.GetInvocationList())
        {
            try
            {
                observer(action);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }
    }

    public void Pause()
    {
        _isPaused = true;
        _session?.Pause();
    }

    public void Resume()
    {
        _isPaused = false;
        _session?.Resume();
    }

    /// <summary>
    /// 设置当前 Action 的基础播放速度（收敛到 [0, 1]）。最终速度仍会叠加外部修正。
    /// </summary>
    public void SetBaseSpeed(double speed)
    {
        _baseSpeed = SanitizeSpeed(speed);
        SyncPlaybackSpeedToSession();
    }

    /// <summary>
    /// 添加一个外部临时速度修正，返回的 token 必须在效果结束/中断时释放。
    /// </summary>
    public SpeedModifierToken AddExternalSpeedModifier(
        float scale,
        SpeedModifierBlendMode blendMode = SpeedModifierBlendMode.Min,
        string debugName = null)
    {
        SpeedModifierToken token = _externalSpeedModifiers.Add(scale, blendMode, debugName);
        SyncPlaybackSpeedToSession();
        return token;
    }

    public bool UpdateExternalSpeedModifier(
        SpeedModifierToken token,
        float scale,
        SpeedModifierBlendMode blendMode = SpeedModifierBlendMode.Min,
        string debugName = null)
    {
        bool updated = _externalSpeedModifiers.Update(token, scale, blendMode, debugName);
        if (updated)
            SyncPlaybackSpeedToSession();

        return updated;
    }

    public bool RemoveExternalSpeedModifier(SpeedModifierToken token)
    {
        bool removed = _externalSpeedModifiers.Remove(token);
        if (removed)
            SyncPlaybackSpeedToSession();

        return removed;
    }

    public void ClearExternalSpeedModifiers()
    {
        if (_externalSpeedModifiers.Count == 0)
            return;

        _externalSpeedModifiers.Clear();
        SyncPlaybackSpeedToSession();
    }

    internal bool PlayActionFrame(float deltaSeconds)
    {
        if (_fixedTickSession != null)
            return false;

        ActionRuntimePlaybackSession session = _session;
        if (session == null || CurrentAction == null)
            return false;

        try
        {
            session.SetSpeed(PlaybackSpeed);
            bool openedFrame = session.TryPlayFrame(deltaSeconds);
            if (ReferenceEquals(session, _session))
                SyncPublicPlaybackState();
            if (!openedFrame)
                return false;

            _fixedTickSession = session;
            return true;
        }
        catch (Exception exception)
        {
            HandleSessionException(session, exception);
            return false;
        }
    }

    internal void FinishActionFrame()
    {
        ActionRuntimePlaybackSession session = _fixedTickSession;
        _fixedTickSession = null;

        if (session == null || !session.HasOpenFrame)
            return;

        try
        {
            session.FinishFrame();
            if (ReferenceEquals(session, _session))
                SyncPublicPlaybackState();
        }
        catch (Exception exception)
        {
            HandleSessionException(session, exception);
        }
    }

    internal void CancelAction()
    {
        ActionRuntimePlaybackSession session = _fixedTickSession;
        _fixedTickSession = null;

        if (session == null)
            return;

        try
        {
            session.Cancel();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }

        if (ReferenceEquals(session, _session) && CurrentAction == session.Action)
            FailCurrentAction(CurrentAction, session);
    }

    private bool TryValidateActionAsset(ActionAsset actionAsset, out string warning)
    {
        if (actionAsset == null)
        {
            warning = "Action playback failed: ActionAsset is null.";
            return false;
        }

        if (actionAsset is ActionSequence sequence)
        {
            if (!sequence.TryValidate(out warning)) return false;
        }
        else if (actionAsset.Timeline == null)
        {
            warning = "Action playback failed: Action is missing ActionSegment.";
            return false;
        }

        warning = null;
        return true;
    }

    private void DecideSequenceStep(ActionInstance action)
    {
        ActionRuntimePlaybackSession playback = _session;
        if (playback == null) return;
        try
        {
            playback.DecideSequenceStep();
            if (ReferenceEquals(_session, playback))
                SyncPublicPlaybackState();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            FailCurrentAction(action, playback);
        }
    }

    private void BindSession(ActionRuntimePlaybackSession session)
    {
        UnbindSession(_session);
        _session = session;
        if (_session != null)
            _session.Completed += HandleSessionCompleted;
    }

    private void UnbindSession(ActionRuntimePlaybackSession session)
    {
        if (session != null)
            session.Completed -= HandleSessionCompleted;
    }

    private void DisposeSession(ActionRuntimePlaybackSession session)
    {
        if (session == null)
            return;

        if (ReferenceEquals(_fixedTickSession, session))
            _fixedTickSession = null;

        UnbindSession(session);
        try
        {
            session.Dispose();
        }
        finally
        {
            if (_session == session)
                _session = null;
        }
    }

    private void HandleSessionCompleted(ActionRuntimePlaybackSession session)
    {
        if (session == null || session != _session || CurrentAction == null || _isFinalizingAction)
            return;

        ActionInstance finished = CurrentAction;

        if (finished.Config is not ActionSequence && finished.Config.IsLoop)
        {
            try
            {
                session.Restart();
                session.SetSpeed(PlaybackSpeed);
                SyncPublicPlaybackState();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                FailCurrentAction(finished, session);
            }
            return;
        }

        EndInstance(finished, session, ActionEndReason.Completed);
    }

    private void FailCurrentAction(ActionInstance action, ActionRuntimePlaybackSession session)
    {
        if (action == null)
        {
            DisposeSession(session);
            ResetPublicPlaybackState();
            return;
        }

        SafeStopSession(session);
        EndInstance(action, session, ActionEndReason.Failed);
    }

    private void HandleSessionException(ActionRuntimePlaybackSession session, Exception exception)
    {
        Debug.LogException(exception, this);

        if (ReferenceEquals(_fixedTickSession, session))
            _fixedTickSession = null;

        if (ReferenceEquals(session, _session) && CurrentAction == session.Action)
            FailCurrentAction(CurrentAction, session);
        else
            SafeStopSession(session);
    }

    private void SafeStopSession(ActionRuntimePlaybackSession session)
    {
        if (session == null)
            return;

        try
        {
            session.Stop();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private void FinalizeCurrentAction(ActionInstance action, ActionRuntimePlaybackSession session)
    {
        if (action == null || _isFinalizingAction)
            return;

        _isFinalizingAction = true;
        try
        {
            if (CurrentAction == action)
                CurrentAction = null;

            _isPaused = false;
            action.OnExit();
            ResetPublicPlaybackState();
        }
        finally
        {
            _isFinalizingAction = false;
            try
            {
                DisposeSession(session);
            }
            finally
            {
                // Restore only after Action-owned tags and playback resources have been released.
            }
        }
    }

    /// <summary>
    /// 防御性同步：将最终 PlaybackSpeed 同步到当前播放载体。
    /// </summary>
    private void SyncPlaybackSpeedToSession()
    {
        ActionRuntimePlaybackSession session = _session;
        if (session == null)
            return;

        try
        {
            session.SetSpeed(PlaybackSpeed);
        }
        catch (Exception exception)
        {
            HandleSessionException(session, exception);
        }
    }

    private void SyncPublicPlaybackState()
    {
        ActionRuntimePlaybackSession session = _session;
        if (session == null || CurrentAction == null)
        {
            ResetPublicPlaybackState();
            return;
        }

        CurrentFrame = session.CurrentFrame;
        CurrentFrameRate = session.FrameRate;
        TotalFrames = session.TotalFrames;
        CurrentAction.UpdateNormalizedTime(session.NormalizedTime);
    }

    private void ResetPublicPlaybackState()
    {
        CurrentFrame = 0;
        CurrentFrameRate = 0;
        TotalFrames = 0;
    }

    private static double SanitizeSpeed(double speed)
    {
        if (double.IsNaN(speed) || double.IsInfinity(speed))
            return 1.0;

        return Math.Max(0.0, Math.Min(1.0, speed));
    }

#if UNITY_EDITOR
    public string GetExternalSpeedModifierDebugText()
    {
        return _externalSpeedModifiers.GetDebugText();
    }
#endif
}
