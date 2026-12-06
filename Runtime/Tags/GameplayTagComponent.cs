using CombatSample.Tags.GameObjects;
using UnityEngine;

namespace CombatSample.Tags
{
    /// <summary>Optional initial persistent tags. Actor uses the same GameObject-owned container.</summary>
    [DisallowMultipleComponent]
    public sealed class GameplayTagComponent : MonoBehaviour
    {
        [SerializeField] private TagReference[] initialTags = System.Array.Empty<TagReference>();
        private void Awake()
        {
            TagContainer container = gameObject.GetTagContainer();
            if (initialTags == null) return;
            foreach (TagReference reference in initialTags)
            {
                if (reference == null || reference.IsEmpty) continue;
                Tag tag = reference.GetTag();
                if (tag == null)
                {
                    Debug.LogWarning($"GameplayTagComponent on '{name}' references missing tag ID {reference.Id}.", this);
                    continue;
                }
                container.AddTag(tag);
            }
        }
    }
}
