using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;

namespace CombatSample.Serialization.Editor
{
    /// <summary>Finds and caches custom property drawers for concrete types.</summary>
    public static class PropertyDrawerCache
    {
        private static readonly Dictionary<Type, PropertyDrawer> Drawers = new Dictionary<Type, PropertyDrawer>();
        private static List<Registration> registrations;

        private readonly struct Registration
        {
            public readonly Type TargetType;
            public readonly Type DrawerType;
            public readonly bool UseForChildren;

            public Registration(Type targetType, Type drawerType, bool useForChildren)
            {
                TargetType = targetType;
                DrawerType = drawerType;
                UseForChildren = useForChildren;
            }
        }

        public static bool TryGetPropertyDrawer(Type type, out PropertyDrawer drawer)
        {
            drawer = null;
            if (type == null) return false;
            if (Drawers.TryGetValue(type, out drawer)) return drawer != null;

            if (registrations == null) registrations = GetRegistrations();
            Type drawerType = FindDrawerType(type);
            if (drawerType != null)
            {
                try { drawer = (PropertyDrawer)Activator.CreateInstance(drawerType, nonPublic: true); }
                catch (Exception)
                {
                    // A broken custom drawer must not interrupt Inspector drawing.
                    drawer = null;
                }
            }

            // Cache misses and construction failures as well as successful instances.
            Drawers.Add(type, drawer);
            return drawer != null;
        }

        private static Type FindDrawerType(Type type)
        {
            for (Type current = type; current != null; current = current.BaseType)
                foreach (var registration in registrations)
                    if (registration.TargetType == current && (current == type || registration.UseForChildren))
                        return registration.DrawerType;
            return null;
        }

        private static List<Registration> GetRegistrations()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var targetField = typeof(CustomPropertyDrawer).GetField("m_Type", flags);
            var childrenField = typeof(CustomPropertyDrawer).GetField("m_UseForChildren", flags);
            var result = new List<Registration>();
            if (targetField == null || childrenField == null) return result;

            foreach (Type drawerType in TypeCache.GetTypesDerivedFrom<PropertyDrawer>()
                .OrderBy(type => type.AssemblyQualifiedName, StringComparer.Ordinal))
            {
                if (drawerType.IsAbstract || drawerType.ContainsGenericParameters) continue;
                foreach (var attribute in drawerType.GetCustomAttributes<CustomPropertyDrawer>(inherit: false))
                {
                    var targetType = targetField.GetValue(attribute) as Type;
                    if (targetType != null)
                        result.Add(new Registration(targetType, drawerType, (bool)childrenField.GetValue(attribute)));
                }
            }
            return result;
        }
    }
}
