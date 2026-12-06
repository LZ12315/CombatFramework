using System;
using System.Collections.Generic;
using UnityEditor;

namespace CombatSample.Serialization.Editor
{
    /// <summary>Provides managed-reference assignment and non-destructive child iteration.</summary>
    public static class SerializedPropertyExtensions
    {
        public static object SetManagedReference(this SerializedProperty property, Type type)
        {
            if (property == null) throw new ArgumentNullException(nameof(property));
            object instance = type == null ? null : Activator.CreateInstance(type, nonPublic: true);
            property.managedReferenceValue = instance;
            return instance;
        }

        public static IEnumerable<SerializedProperty> GetChildProperties(this SerializedProperty property)
        {
            if (property == null) throw new ArgumentNullException(nameof(property));
            int childDepth = property.depth + 1;
            using (var current = property.Copy())
            using (var end = property.GetEndProperty())
            {
                bool hasNext = current.NextVisible(enterChildren: true);
                while (hasNext && !SerializedProperty.EqualContents(current, end) && current.depth >= childDepth)
                {
                    if (current.depth == childDepth) yield return current.Copy();
                    // Skip descendants, including cyclic managed-reference graphs.
                    hasNext = current.NextVisible(enterChildren: false);
                }
            }
        }
    }
}
