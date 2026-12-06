using System;
using System.Collections.Generic;
using UnityEngine;

namespace CombatSample.Tags.GameObjects
{
    /// <summary>Main-thread snapshot queries over registered, live, nonempty objects (including inactive objects).</summary>
    public static class GameObjectTagQuery
    {
        public static IReadOnlyList<GameObject> GetAllWithTag(Tag tag)
        {
            if (tag == null) throw new ArgumentNullException(nameof(tag));
            return GetAllWithCondition(container => container.HasTag(tag));
        }
        public static IReadOnlyList<GameObject> GetAllWithAnyTag(TagContainer tags)
        {
            if (tags == null) throw new ArgumentNullException(nameof(tags));
            return GetAllWithCondition(container => container.HasAny(tags));
        }
        public static IReadOnlyList<GameObject> GetAllWithAllTags(TagContainer tags)
        {
            if (tags == null) throw new ArgumentNullException(nameof(tags));
            return GetAllWithCondition(container => container.HasAll(tags));
        }
        public static IReadOnlyList<GameObject> GetAllWithQuery(TagQueryBase query)
        {
            if (query == null) throw new ArgumentNullException(nameof(query));
            return GetAllWithCondition(query.Match);
        }
        public static IReadOnlyList<GameObject> GetAllWithCondition(Func<TagContainer, bool> condition)
        {
            if (condition == null) throw new ArgumentNullException(nameof(condition));
            var matches = new List<GameObject>();
            foreach (GameObject owner in GameObjectTagExtensions.SnapshotOwners())
                if (owner != null && GameObjectTagExtensions.TryGetContainer(owner, out var container) &&
                    container.Tags.Count > 0 && condition(container) && owner != null && container.Tags.Count > 0)
                    matches.Add(owner);
            return matches.AsReadOnly();
        }
    }
}
