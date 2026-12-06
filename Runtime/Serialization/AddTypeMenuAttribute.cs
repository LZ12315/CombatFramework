using System;
using System.Linq;

namespace CombatSample.Serialization
{
    /// <summary>Defines the menu path and sort order of a selectable type.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Interface,
        AllowMultiple = false, Inherited = false)]
    public sealed class AddTypeMenuAttribute : Attribute
    {
        public string MenuName { get; }
        public int Order { get; }

        public AddTypeMenuAttribute(string menuName, int order = 0)
        {
            MenuName = menuName;
            Order = order;
        }

        public string[] GetSplittedMenuName()
        {
            if (string.IsNullOrWhiteSpace(MenuName)) return Array.Empty<string>();
            return MenuName.Split('/').Select(segment => segment.Trim())
                .Where(segment => segment.Length > 0).ToArray();
        }

        public string GetTypeNameWithoutPath()
        {
            var segments = GetSplittedMenuName();
            return segments.Length == 0 ? null : segments[segments.Length - 1];
        }
    }
}
