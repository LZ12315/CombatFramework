using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using UnityEngine.UIElements;

namespace CombatSample.Tags.Editor
{
    [InitializeOnLoad]
    internal static class TagEditorLoader
    {
        static TagEditorLoader() => GameplayTagCatalog.ConfigureLoader();
    }

    [CustomPropertyDrawer(typeof(TagReference))]
    public sealed class TagReferencePropertyDrawer : PropertyDrawer
    {
        private static GUIStyle _manageButtonStyle;

        public static void EnsureTagCatalogLoaded() { _ = TagRegistry.Current; }

        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            var serializedObject = property.serializedObject;
            string propertyPath = property.propertyPath;
            return new IMGUIContainer(() => {
                if (serializedObject == null) return;
                UnityEngine.Object[] targets;
                try { targets = serializedObject.targetObjects; }
                catch (ObjectDisposedException) { return; }
                catch (ArgumentNullException) { return; }
                if (targets == null || targets.Length == 0) return;
                for (int i = 0; i < targets.Length; i++)
                    if (targets[i] == null) return;
                try
                {
                    serializedObject.UpdateIfRequiredOrScript();
                    SerializedProperty current = serializedObject.FindProperty(propertyPath);
                    if (current == null || current.FindPropertyRelative("TagId") == null) return;
                    OnGUI(EditorGUILayout.GetControlRect(), current, new GUIContent(current.displayName, current.tooltip));
                    serializedObject.ApplyModifiedProperties();
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            });
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            try
            {
                SerializedProperty id = property.FindPropertyRelative("TagId");
                if (id == null) { EditorGUI.LabelField(position, label.text, "Invalid tag reference"); return; }
                var targets = property.serializedObject.targetObjects;
                string path = id.propertyPath;
                bool mixed = id.hasMultipleDifferentValues;
                DrawSelector(position, label, id.intValue, mixed, selectedId => {
                    ApplySerializedSelection(targets, path, selectedId);
                });
            }
            finally { EditorGUI.EndProperty(); }
        }

        internal static void ApplySerializedSelection(UnityEngine.Object[] targets, string path, int selectedId)
        {
            // Reacquire the property after the popup closes; never retain a list iterator.
            foreach (UnityEngine.Object target in targets) if (target == null) return;
            using (var objects = new SerializedObject(targets))
            {
                objects.Update();
                SerializedProperty field = objects.FindProperty(path);
                if (field == null) return;
                field.intValue = selectedId;
                objects.ApplyModifiedProperties();
            }
        }

        // NodeCanvas uses reflected objects, so its adapter owns Undo and persistence.
        public static void DrawField(Rect position, GUIContent label, TagReference reference,
            Action beforeChange, Action<TagReference> afterChange)
        {
            DrawSelector(position, label, reference?.Id ?? 0, false, id => {
                if ((reference?.Id ?? 0) == id) return;
                beforeChange?.Invoke();
                TagReference selected = reference ?? new TagReference();
                selected.SetId(id);
                afterChange?.Invoke(selected);
            });
        }

        private static GUIStyle GetManageButtonStyle()
        {
            if (_manageButtonStyle != null) return _manageButtonStyle;
            _manageButtonStyle = new GUIStyle(EditorStyles.miniButton)
            {
                padding = new RectOffset(2, 2, 1, 1),
                alignment = TextAnchor.MiddleCenter
            };
            return _manageButtonStyle;
        }

        private static void DrawSelector(Rect position, GUIContent label, int id, bool mixed, Action<int> select)
        {
            bool hasLabel = label != null && (!string.IsNullOrEmpty(label.text) || label.image != null);
            Rect field = hasLabel ? EditorGUI.PrefixLabel(position, label) : EditorGUI.IndentedRect(position);
            const float manageWidth = 22f;
            const float gap = 2f;
            Rect manage = new Rect(field.xMax - manageWidth, field.y, manageWidth, field.height);
            field.width = Mathf.Max(0f, field.width - manageWidth - gap);
            string manageTooltip = !mixed && id != 0 ? "Locate tag in Gameplay Tags Manager" : "Open Gameplay Tags Manager";
            Texture tagIcon = EditorGUIUtility.IconContent("FilterByLabel")?.image;
            GUIContent manageContent = tagIcon != null
                ? new GUIContent(tagIcon, manageTooltip)
                : new GUIContent("...", manageTooltip);
            if (GUI.Button(manage, manageContent, GetManageButtonStyle()))
                GameplayTagManagerWindow.Open(mixed ? 0 : id);
            TagCatalog catalog;
            try { catalog = TagRegistry.Current; }
            catch (Exception error)
            {
                GUI.Label(field, new GUIContent("Tag catalog unavailable", error.Message), EditorStyles.helpBox);
                return;
            }
            Tag tag = catalog.Find(id);
            bool missing = !mixed && id != 0 && tag == null;
            string text = mixed ? "—" : id == 0 ? "None" : tag?.FullTagName ?? ("Missing Tag (" + id + ")");
            string tooltip = missing
                ? $"Tag ID {id} was not found in active catalogs.\nIt may have been deleted or its catalog is not loaded."
                : (tag != null ? $"{tag.FullTagName}\nID: {tag.Id}" : text);
            Color previousBg = GUI.backgroundColor;
            if (missing)
            {
                // Bounded muted crimson tint matching the project's Missing semantic color (Dark/Light).
                GUI.backgroundColor = EditorGUIUtility.isProSkin
                    ? new Color(1.0f, 0.54f, 0.56f, 1f)
                    : new Color(0.95f, 0.71f, 0.72f, 1f);
            }
            try
            {
                if (GUI.Button(field, new GUIContent(text, tooltip), EditorStyles.popup))
                    new TagDropdown(catalog, mixed ? 0 : id, select).Show(field);
            }
            finally { GUI.backgroundColor = previousBg; }
        }

        private sealed class TagDropdown : AdvancedDropdown
        {
            private readonly TagCatalog _catalog;
            private readonly int _current;
            private readonly Action<int> _select;
            private readonly Dictionary<int, int> _selection = new Dictionary<int, int>();
            private int _nextItemId;

            public TagDropdown(TagCatalog catalog, int current, Action<int> select) : base(new AdvancedDropdownState())
            {
                _catalog = catalog; _current = current; _select = select;
                minimumSize = new Vector2(360, 320);
            }

            protected override AdvancedDropdownItem BuildRoot()
            {
                _selection.Clear(); _nextItemId = 1;
                var root = new AdvancedDropdownItem("Gameplay Tags");
                root.AddChild(Selectable("None", 0));
                foreach (Tag tag in _catalog.Tags)
                    if (tag.ParentTag == null) root.AddChild(BuildTag(tag));
                return root;
            }

            private AdvancedDropdownItem BuildTag(Tag tag)
            {
                if (tag.ChildrenTags.Count == 0) return Selectable(tag.FullTagName, tag.Id);
                var branch = new AdvancedDropdownItem(tag.TagName) { id = _nextItemId++ };
                branch.AddChild(Selectable("Select: " + tag.FullTagName, tag.Id));
                foreach (Tag child in tag.ChildrenTags) branch.AddChild(BuildTag(child));
                return branch;
            }

            private AdvancedDropdownItem Selectable(string text, int tagId)
            {
                var item = new AdvancedDropdownItem((_current == tagId ? "✓ " : "") + text) { id = _nextItemId++ };
                _selection.Add(item.id, tagId);
                return item;
            }

            protected override void ItemSelected(AdvancedDropdownItem item)
            {
                if (_selection.TryGetValue(item.id, out int tagId)) _select(tagId);
            }
        }
    }

    internal sealed class TagCatalogPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (string[] group in new[] { imported, deleted, moved, movedFrom })
                if (Array.Exists(group, path => path.Contains("/Resources/Tags/") || path.EndsWith("/Resources/Tags", StringComparison.Ordinal)))
                {
                    EditorApplication.delayCall += () => {
                        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                        try { TagRegistry.Reload(); }
                        catch (Exception error) { Debug.LogError(error.Message); }
                    };
                    return;
                }
        }
    }
}
