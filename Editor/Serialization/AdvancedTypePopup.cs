using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace CombatSample.Serialization.Editor
{
    public sealed class AdvancedTypePopupItem : AdvancedDropdownItem
    {
        public Type Type { get; }

        public AdvancedTypePopupItem(Type type, string name) : base(name)
        {
            Type = type;
        }
    }

    /// <summary>Searchable Unity-native dropdown for selecting concrete managed-reference types.</summary>
    public sealed class AdvancedTypePopup : AdvancedDropdown
    {
        private const float DefaultMinWidth = 240f;
        private const float LineHeight = 20f;
        private const float HeaderPadding = 46f;

        private readonly Type[] _types;
        private readonly Type _currentType;
        private readonly int _maxLineCount;
        private readonly bool _includeNull;

        public event Action<AdvancedTypePopupItem> OnItemSelected;

        public AdvancedTypePopup(IEnumerable<Type> types, int maxLineCount, AdvancedDropdownState state)
            : this(types, maxLineCount, state, null, true)
        {
        }

        public AdvancedTypePopup(IEnumerable<Type> types, int maxLineCount, AdvancedDropdownState state, Type currentType, bool includeNull = true)
            : base(state ?? new AdvancedDropdownState())
        {
            _types = types == null ? Array.Empty<Type>() : types.Where(t => t != null).ToArray();
            _maxLineCount = Mathf.Max(1, maxLineCount);
            _currentType = currentType;
            _includeNull = includeNull;
            int extraLines = _includeNull ? 1 : 0;
            int visibleLines = Mathf.Clamp(_types.Length + extraLines, 3, _maxLineCount);
            minimumSize = new Vector2(DefaultMinWidth, visibleLines * LineHeight + HeaderPadding);
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            int nextId = 1;
            var root = new AdvancedDropdownItem("Select Type");
            if (_includeNull)
            {
                string nullLabel = _currentType == null ? "✓ " + TypeMenuUtility.NullDisplayName : TypeMenuUtility.NullDisplayName;
                root.AddChild(new AdvancedTypePopupItem(null, nullLabel) { id = nextId++ });
            }

            var folders = new Dictionary<string, AdvancedDropdownItem>(StringComparer.Ordinal);
            foreach (Type type in TypeMenuUtility.OrderByType(_types))
            {
                string[] segments = TypeMenuUtility.GetSplittedTypePath(type);
                AdvancedDropdownItem parent = root;
                string folderKey = "";
                for (int i = 0; i < segments.Length - 1; i++)
                {
                    folderKey = folderKey.Length == 0 ? segments[i] : folderKey + "/" + segments[i];
                    if (!folders.TryGetValue(folderKey, out AdvancedDropdownItem folder))
                    {
                        folder = new AdvancedDropdownItem(segments[i]) { id = nextId++ };
                        parent.AddChild(folder);
                        folders.Add(folderKey, folder);
                    }
                    parent = folder;
                }

                string leafName = TypeMenuUtility.GetDisplayName(type);
                if (type == _currentType) leafName = "✓ " + leafName;
                parent.AddChild(new AdvancedTypePopupItem(type, leafName) { id = nextId++ });
            }

            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is AdvancedTypePopupItem typeItem)
                OnItemSelected?.Invoke(typeItem);
        }
    }
}
