using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(ActorActionController))]
public sealed class PlayerActorController : MonoBehaviour
{
    [SerializeField] private PlayerActionSet _actions;
    public PlayerActionSet ActionSet => _actions;

    [Header("Targeting")]
    [SerializeField, Min(0f), Tooltip("Radius used to find a soft auto target while not locked.")]
    private float autoAcquireRadius = 15f;

    [SerializeField, Min(0f), Tooltip("Radius used to keep or reacquire a target while locked.")]
    private float lockRetainRadius = 25f;

    [Header("Runtime State")]
    [SerializeField, Tooltip("Runtime lock mode. Change through the lock API during play.")]
    private Enums.LockMode lockMode = Enums.LockMode.None;

    [SerializeField, Tooltip("Runtime target resolved by auto-acquire or lock APIs.")]
    private GameObject currentTarget;

    public GameObject CurrentTarget => currentTarget;
    public Enums.LockMode LockMode => lockMode;
    public bool IsLocked => lockMode != Enums.LockMode.None;
    // Records transient clear/relock or target switches even within one input tick.
    internal long LockRevision { get; private set; }

    private void Awake()
    {
        var actor = GetComponent<Actor>();
        if (actor != null && actor.playerController == null)
            actor.playerController = this;
    }

    private void OnDisable() => LockRevision++;

    private void Update()
    {
        MaintainTarget();
    }

    #region === Target Acquisition ===

    private void MaintainTarget()
    {
        if (lockMode == Enums.LockMode.None)
        {
            SetLockState(FindBestAutoTarget()?.gameObject, lockMode);
        }
        else
        {
            if (IsValidTarget(currentTarget, lockRetainRadius))
            {
                // keep current lock target
            }
            else if (TryFindBestLockFallback(out var fallback))
            {
                SetLockState(fallback, lockMode);
            }
            else
            {
                ClearLock();
            }
        }
    }

    private ActorVitals FindBestAutoTarget()
    {
        ActorVitals best = null;
        float bestScore = float.MinValue;
        ActorVitals previousTarget = currentTarget != null ? currentTarget.GetComponent<ActorVitals>() : null;

        for (int i = ActorVitals.ActiveVitals.Count - 1; i >= 0; i--)
        {
            ActorVitals candidate = ActorVitals.ActiveVitals[i];
            if (candidate == null) continue;

            if (!IsValidTarget(candidate.gameObject, autoAcquireRadius)) continue;

            float score = ScoreTarget(candidate, previousTarget, autoAcquireRadius);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    private bool TryFindBestLockFallback(out GameObject fallback)
    {
        ActorVitals best = null;
        float bestScore = float.MinValue;

        for (int i = ActorVitals.ActiveVitals.Count - 1; i >= 0; i--)
        {
            ActorVitals candidate = ActorVitals.ActiveVitals[i];
            if (candidate == null) continue;

            if (!IsValidTarget(candidate.gameObject, lockRetainRadius)) continue;

            float score = ScoreTarget(candidate, null, lockRetainRadius);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        fallback = best != null ? best.gameObject : null;
        return fallback != null;
    }

    private bool IsValidTarget(GameObject target, float radius)
    {
        if (target == null) return false;
        if (!target.activeInHierarchy) return false;
        if (target == gameObject) return false;

        ActorVitals vitals = target.GetComponent<ActorVitals>();
        if (vitals == null) return false;
        if (!vitals.isActiveAndEnabled || vitals.IsDead) return false;

        float dist = Vector3.Distance(transform.position, target.transform.position);
        return dist <= radius;
    }

    private float ScoreTarget(ActorVitals candidate, ActorVitals currentTarget, float scoreRadius)
    {
        Vector3 toTarget = candidate.transform.position - transform.position;
        float dist = toTarget.magnitude;

        // Distance score: closer is better (0 to 1 range)
        float distScore = 1f - Mathf.Clamp01(dist / Mathf.Max(0.001f, scoreRadius));

        // Forward facing bonus: prefer targets in front (0 to 0.5 range)
        Vector3 forward = transform.forward;
        Vector3 toTargetXZ = toTarget;
        forward.y = 0f;
        toTargetXZ.y = 0f;
        float angleScore = 0f;
        if (toTargetXZ.sqrMagnitude > 0.001f)
        {
            float dot = Vector3.Dot(forward.normalized, toTargetXZ.normalized);
            angleScore = (dot + 1f) * 0.25f;
        }

        // Current target retention bonus
        float retainBonus = (currentTarget != null && candidate == currentTarget) ? 0.3f : 0f;

        return distScore + angleScore + retainBonus;
    }

    #endregion

    #region === Lock Control API ===

    /// <summary>Ensures a valid soft lock; repeated calls keep the same valid target. Never downgrades HardLock.</summary>
    public bool TryEnterSoftLock()
    {
        if (lockMode == Enums.LockMode.HardLock) return false;

        GameObject target = IsValidTarget(currentTarget, lockRetainRadius)
            ? currentTarget
            : FindBestAutoTarget()?.gameObject;
        if (target == null) return false;

        SetLockState(target, Enums.LockMode.SoftLock);
        return true;
    }

    public bool TryEnterHardLock()
    {
        if (lockMode == Enums.LockMode.HardLock) return false;

        GameObject target = IsValidTarget(currentTarget, lockRetainRadius)
            ? currentTarget
            : FindBestAutoTarget()?.gameObject;
        if (target == null) return false;

        SetLockState(target, Enums.LockMode.HardLock);
        return true;
    }

    public void ClearLock()
    {
        SetLockState(FindBestAutoTarget()?.gameObject, Enums.LockMode.None);
    }

    private void SetLockState(GameObject target, Enums.LockMode mode)
    {
        if (currentTarget != target || lockMode != mode) LockRevision++;
        currentTarget = target;
        lockMode = mode;
    }

    public void ToggleSoftLock()
    {
        if (lockMode == Enums.LockMode.SoftLock)
            ClearLock();
        else
            TryEnterSoftLock();
    }

    #endregion

    internal void Collect(Actor actor, ActorActionController controller)
    {
        if (_actions == null) return;
        var current = controller.CurrentActionAsset;
        var context = ActionContext.ForParticipants(actor.gameObject, currentTarget);
        foreach (var binding in _actions.Bindings)
        {
            if (binding == null) continue;
            if (binding.TryMatch(actor, current, context, out var match))
                controller.CollectPlayerBinding(binding.targetAction, context, match);
        }
    }
}

public partial class Enums
{
    public enum LockMode
    {
        None, SoftLock, HardLock
    }
}
