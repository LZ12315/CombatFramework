using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;

namespace CombatSample.Serialization.Editor
{
    /// <summary>Provides consistent managed-reference menu paths, labels and ordering.</summary>
    public static class TypeMenuUtility
    {
        public const string NullDisplayName = "None";

        public static AddTypeMenuAttribute GetAttribute(Type type) =>
            type?.GetCustomAttribute<AddTypeMenuAttribute>(inherit: false);

        public static string[] GetSplittedTypePath(Type type)
        {
            if (type == null) return Array.Empty<string>();
            var customPath = GetAttribute(type)?.GetSplittedMenuName();
            if (customPath != null && customPath.Length > 0) return customPath;
            return (type.FullName ?? type.Name).Replace('+', '.').Replace('/', '.')
                .Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
        }

        public static string GetDisplayName(Type type)
        {
            if (type == null) return NullDisplayName;
            return GetAttribute(type)?.GetTypeNameWithoutPath() ?? ObjectNames.NicifyVariableName(type.Name);
        }

        public static IEnumerable<Type> OrderByType(IEnumerable<Type> source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            return source.OrderBy(type => GetAttribute(type)?.Order ?? 0)
                .ThenBy(type => string.Join("/", GetSplittedTypePath(type)), StringComparer.Ordinal);
        }
    }
}
