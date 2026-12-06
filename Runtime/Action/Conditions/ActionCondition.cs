using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public abstract class ActionCondition
{
    [Tooltip("Invert the result of this gameplay condition.")]
    public bool invertResult;

    public virtual bool IsConfigurationValid => true;
    public bool Check(Actor actor) => Check(actor, ActionContext.ForSelf(actor));

    public bool Check(Actor actor, ActionContext context)
    {
        if (actor == null || !IsConfigurationValid || !CanEvaluate(actor)) return false;
        bool result = OnCheck(actor, context);
        return invertResult ? !result : result;
    }

    internal static bool ValidGameplay(IReadOnlyList<ActionCondition> conditions, out int index)
    {
        for (index = 0; conditions != null && index < conditions.Count; index++)
        {
            if (conditions[index] == null || !conditions[index].IsConfigurationValid) return false;
        }
        index = -1;
        return true;
    }

    internal static bool CheckGameplay(IReadOnlyList<ActionCondition> conditions, Actor actor, ActionContext context, out int invalidIndex)
    {
        if (!ValidGameplay(conditions, out invalidIndex) || actor == null) return false;
        for (int i = 0; conditions != null && i < conditions.Count; i++)
            if (!conditions[i].Check(actor, context)) return false;
        return true;
    }

    protected virtual bool CanEvaluate(Actor actor) => true;
    protected abstract bool OnCheck(Actor actor);
    protected virtual bool OnCheck(Actor actor, ActionContext context) => OnCheck(actor);
}
