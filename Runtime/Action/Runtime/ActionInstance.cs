using System.Linq;

public class ActionInstance
{
    private readonly ActionSequenceStep[] _steps;

    public ActionAsset Config { get; }

    /// <summary>Zero-based step within the running sequence. Ordinary actions have one timeline.</summary>
    public int StepIndex { get; internal set; }

    internal ActionSequenceStep SequenceStep => _steps?[StepIndex];

    internal bool IsFinalStep => _steps == null || StepIndex == _steps.Length - 1;

    internal ActionSegment CurrentTimeline =>
        _steps != null ? SequenceStep.Segment : Config.Timeline;

    public ActionData RuntimeData { get; private set; }

    /// <summary>本次 Action 开始时的上下文快照；无快照需求时为 default。</summary>
    public ActionContext Context { get; private set; }

    /// <summary>当前持有此 ActionInstance 的 Actor，OnEnter 时赋值，OnExit 时清空。</summary>
    public Actor Actor { get; private set; }

    internal ActionInstance(ActionAsset config)
    {
        Config = config;
        if (config is ActionSequence sequence) _steps = sequence.Steps.ToArray();
        ResetRuntimeData();
    }

    internal void OnEnter(Actor actor, ActionContext context)
    {
        Actor = actor;
        Context = context;
    }

    internal void OnExit()
    {
        Actor = null;
        Context = default;
    }

    internal void UpdateNormalizedTime(double normalizedTime)
    {
        var currentData = RuntimeData;
        currentData.normalizedTime = normalizedTime;
        RuntimeData = currentData;
    }

    internal void ResetRuntimeData()
    {
        RuntimeData = new ActionData
        {
            normalizedTime = 0
        };
    }

}
