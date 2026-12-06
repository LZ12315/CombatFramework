using System;
using UnityEngine;

namespace CombatSample.Serialization
{
    /// <summary>Marks a managed-reference field for concrete type selection in the Inspector.</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false)]
    public sealed class SubclassSelectorAttribute : PropertyAttribute { }
}
