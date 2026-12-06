using System;

namespace CombatSample.Serialization
{
    /// <summary>Excludes a type from managed-reference selection menus.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Interface,
        AllowMultiple = false, Inherited = false)]
    public sealed class HideInTypeMenuAttribute : Attribute { }
}
