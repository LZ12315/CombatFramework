using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(ActorActionController))]
public sealed class PlayerActionController : MonoBehaviour
{
    [SerializeField] private PlayerActionSet _actions;
    public PlayerActionSet ActionSet => _actions;

    internal void Collect(Actor actor, ActorActionController controller)
    {
        if (_actions == null) return;
        var current = controller.CurrentActionAsset;
        var context = ActionContext.ForSelf(actor);
        foreach (var binding in _actions.Bindings)
        {
            if (binding == null) continue;
            if (binding.TryMatch(actor, current, context, out var match))
                controller.CollectPlayerBinding(binding.targetAction, context, match);
        }
    }
}
