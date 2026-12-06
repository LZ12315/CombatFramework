using System;
using System.Collections.Generic;
using UnityEditor;

namespace CombatSample.Serialization.Editor
{
    /// <summary>Resolves Unity's serialized managed-reference type names.</summary>
    public static class ManagedReferenceUtility
    {
        private static readonly Dictionary<string, Type> Types = new Dictionary<string, Type>(StringComparer.Ordinal);

        public static Type GetType(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName)) return null;
            if (Types.TryGetValue(typeName, out var cached)) return cached;

            int separator = typeName.IndexOf(' ');
            if (separator <= 0 || separator == typeName.Length - 1) return null;
            string assemblyPart = typeName.Substring(0, separator);
            // Unity uses '/' for nested types; reflection expects '+'.
            string typePart = typeName.Substring(separator + 1).Trim().Replace('/', '+');
            if (typePart.Length == 0) return null;

            Type type = Type.GetType($"{typePart}, {assemblyPart}");
            // Failed lookups may succeed after another assembly loads.
            if (type != null) Types.Add(typeName, type);
            return type;
        }

        public static Type GetFieldType(SerializedProperty property)
        {
            if (property == null) throw new ArgumentNullException(nameof(property));
            return GetType(property.managedReferenceFieldTypename);
        }
    }
}
