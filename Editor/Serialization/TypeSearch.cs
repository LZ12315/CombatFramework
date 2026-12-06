using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;

namespace CombatSample.Serialization.Editor
{
    /// <summary>Finds constructible managed-reference types and caches results until domain reload.</summary>
    public static class TypeSearch
    {
        private static readonly Dictionary<Type, IReadOnlyList<Type>> Types = new Dictionary<Type, IReadOnlyList<Type>>();

        public static IReadOnlyList<Type> GetTypes(Type baseType)
        {
            if (baseType == null) return Array.Empty<Type>();
            if (Types.TryGetValue(baseType, out var cached)) return cached;

            var candidates = new HashSet<Type>();
            if (IsEligible(baseType)) candidates.Add(baseType);
            foreach (Type type in TypeCache.GetTypesDerivedFrom(baseType))
                if (IsEligible(type)) candidates.Add(type);

            var result = TypeMenuUtility.OrderByType(candidates).ToList().AsReadOnly();
            Types.Add(baseType, result);
            return result;
        }

        private static bool IsEligible(Type type)
        {
            return type.IsClass && !type.IsAbstract && !type.IsInterface && !type.IsGenericTypeDefinition
                && !type.ContainsGenericParameters && !typeof(UnityEngine.Object).IsAssignableFrom(type)
                && type.IsSerializable && !type.IsDefined(typeof(HideInTypeMenuAttribute), inherit: false)
                && type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    binder: null, types: Type.EmptyTypes, modifiers: null) != null;
        }
    }
}
