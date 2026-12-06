using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace CombatSample.Tags.GameObjects
{
    public static class GameObjectTagExtensions
    {
        private static ConditionalWeakTable<GameObject, TagContainer> _containers = new ConditionalWeakTable<GameObject, TagContainer>();
        private static readonly List<WeakReference<GameObject>> Owners = new List<WeakReference<GameObject>>();

        public static TagContainer GetTagContainer(this GameObject owner) => owner == null
            ? null : _containers.GetValue(owner, Register);

        private static TagContainer Register(GameObject owner)
        {
            // Prune while registering too, so callers need not run global queries for cleanup.
            Owners.RemoveAll(reference => !reference.TryGetTarget(out var target) || target == null);
            Owners.Add(new WeakReference<GameObject>(owner));
            return new TagContainer();
        }

        internal static List<GameObject> SnapshotOwners()
        {
            var owners = new List<GameObject>();
            Owners.RemoveAll(reference => !reference.TryGetTarget(out var target) || target == null);
            foreach (var reference in Owners)
                if (reference.TryGetTarget(out var target) && target != null) owners.Add(target);
            return owners;
        }

        internal static bool TryGetContainer(GameObject owner, out TagContainer container) => _containers.TryGetValue(owner, out container);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntime()
        {
            _containers = new ConditionalWeakTable<GameObject, TagContainer>();
            Owners.Clear();
        }
    }
}
