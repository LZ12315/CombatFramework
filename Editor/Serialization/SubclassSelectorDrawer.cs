using System;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using UnityEngine.UIElements;

namespace CombatSample.Serialization.Editor
{
    // Native-first polymorphic property drawer aligned with Unity 2022.3 Inspector foldouts and AdvancedDropdown:
    // https://docs.unity3d.com/2022.3/Documentation/Manual/UsingTheInspector.html
    // https://www.foundations.unity.com/patterns/content-organization
    [CustomPropertyDrawer(typeof(SubclassSelectorAttribute))]
    public sealed class SubclassSelectorDrawer : PropertyDrawer
    {
        private const int MaxPopupLineCount = 13;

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
                    if (current == null) return;
                    var label = new GUIContent(current.displayName, current.tooltip);
                    float height = GetPropertyHeight(current, label);
                    Rect rect = EditorGUILayout.GetControlRect(true, height);
                    OnGUI(rect, current, label);
                    serializedObject.ApplyModifiedProperties();
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            });
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.ManagedReference)
                return EditorGUI.GetPropertyHeight(property, label, true);

            float line = EditorGUIUtility.singleLineHeight;
            if (property.hasMultipleDifferentValues || !property.isExpanded)
                return line;

            Type resolvedType = ManagedReferenceUtility.GetType(property.managedReferenceFullTypename);
            if (resolvedType == null)
                return line;

            float spacing = EditorGUIUtility.standardVerticalSpacing;
            if (PropertyDrawerCache.TryGetPropertyDrawer(resolvedType, out PropertyDrawer customDrawer))
                return line + spacing + customDrawer.GetPropertyHeight(property, GUIContent.none);

            float total = line;
            foreach (SerializedProperty child in property.GetChildProperties())
                total += spacing + EditorGUI.GetPropertyHeight(child, true);
            return total;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.ManagedReference)
            {
                EditorGUI.PropertyField(position, property, label, true);
                return;
            }

            EditorGUI.BeginProperty(position, label, property);
            try
            {
                bool mixed = property.hasMultipleDifferentValues;
                string fullTypename = property.managedReferenceFullTypename;
                Type resolvedType = mixed ? null : ManagedReferenceUtility.GetType(fullTypename);
                bool missing = !mixed && !string.IsNullOrEmpty(fullTypename) && resolvedType == null;

                Rect headerRect = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
                bool hasLabel = label != null && (!string.IsNullOrEmpty(label.text) || label.image != null);
                Rect popupRect;

                if (hasLabel)
                {
                    float labelWidth = EditorGUIUtility.labelWidth;
                    Rect labelRect = new Rect(headerRect.x, headerRect.y, labelWidth, headerRect.height);
                    popupRect = new Rect(headerRect.x + labelWidth + 2f, headerRect.y,
                        Mathf.Max(0f, headerRect.width - labelWidth - 2f), headerRect.height);
                    if (!mixed && resolvedType != null)
                        property.isExpanded = EditorGUI.Foldout(labelRect, property.isExpanded, label, true);
                    else
                        EditorGUI.LabelField(labelRect, label);
                }
                else
                {
                    Rect indented = EditorGUI.IndentedRect(headerRect);
                    if (!mixed && resolvedType != null)
                    {
                        const float foldoutWidth = 16f;
                        Rect foldoutRect = new Rect(indented.x, indented.y, foldoutWidth, indented.height);
                        bool previousHierarchy = EditorGUIUtility.hierarchyMode;
                        try
                        {
                            EditorGUIUtility.hierarchyMode = false;
                            property.isExpanded = EditorGUI.Foldout(foldoutRect, property.isExpanded, GUIContent.none, false);
                        }
                        finally { EditorGUIUtility.hierarchyMode = previousHierarchy; }
                        popupRect = new Rect(indented.x + foldoutWidth + 2f, indented.y, Mathf.Max(0f, indented.width - foldoutWidth - 2f), indented.height);
                    }
                    else
                    {
                        popupRect = indented;
                    }
                }

                DrawTypeDropdown(popupRect, property, mixed, missing, fullTypename, resolvedType);

                if (mixed || resolvedType == null || !property.isExpanded)
                    return;

                float y = headerRect.yMax;
                float spacing = EditorGUIUtility.standardVerticalSpacing;
                using (new EditorGUI.IndentLevelScope())
                {
                    if (PropertyDrawerCache.TryGetPropertyDrawer(resolvedType, out PropertyDrawer customDrawer))
                    {
                        float customHeight = customDrawer.GetPropertyHeight(property, GUIContent.none);
                        Rect customRect = new Rect(position.x, y + spacing, position.width, customHeight);
                        customDrawer.OnGUI(customRect, property, GUIContent.none);
                        return;
                    }

                    foreach (SerializedProperty child in property.GetChildProperties())
                    {
                        y += spacing;
                        float childHeight = EditorGUI.GetPropertyHeight(child, true);
                        Rect childRect = new Rect(position.x, y, position.width, childHeight);
                        EditorGUI.PropertyField(childRect, child, true);
                        y += childHeight;
                    }
                }
            }
            finally { EditorGUI.EndProperty(); }
        }

        private static void DrawTypeDropdown(Rect rect, SerializedProperty property, bool mixed, bool missing, string fullTypename, Type resolvedType)
        {
            string displayName = mixed
                ? "—"
                : missing
                    ? $"Missing Type ({ShortMissingTypeName(fullTypename)})"
                    : TypeMenuUtility.GetDisplayName(resolvedType);
            string tooltip = missing
                ? $"Serialized type could not be resolved:\n{fullTypename}"
                : (resolvedType != null ? resolvedType.FullName : TypeMenuUtility.NullDisplayName);

            Color previousBg = GUI.backgroundColor;
            if (missing)
            {
                // Bounded muted crimson tint matching the project's Missing semantic color (Dark/Light).
                GUI.backgroundColor = EditorGUIUtility.isProSkin
                    ? new Color(1.0f, 0.54f, 0.56f, 1f)
                    : new Color(0.95f, 0.71f, 0.72f, 1f);
            }

            bool clicked;
            try { clicked = EditorGUI.DropdownButton(rect, new GUIContent(displayName, tooltip), FocusType.Keyboard); }
            finally { GUI.backgroundColor = previousBg; }

            if (!clicked) return;

            Type baseType = ManagedReferenceUtility.GetFieldType(property);
            var targets = property.serializedObject.targetObjects;
            string path = property.propertyPath;
            var popup = new AdvancedTypePopup(TypeSearch.GetTypes(baseType), MaxPopupLineCount, new AdvancedDropdownState(), mixed ? null : resolvedType);
            popup.OnItemSelected += item => ApplyTypeSelection(targets, path, item.Type);
            popup.Show(rect);
        }

        internal static void ApplyTypeSelection(UnityEngine.Object[] targets, string propertyPath, Type selectedType)
        {
            if (targets == null || targets.Length == 0 || string.IsNullOrEmpty(propertyPath)) return;
            for (int i = 0; i < targets.Length; i++)
                if (targets[i] == null) return;

            Undo.IncrementCurrentGroup();
            foreach (UnityEngine.Object target in targets)
            {
                using (var serializedObject = new SerializedObject(target))
                {
                    serializedObject.Update();
                    SerializedProperty property = serializedObject.FindProperty(propertyPath);
                    if (property == null || property.propertyType != SerializedPropertyType.ManagedReference) continue;
                    property.SetManagedReference(selectedType);
                    property.isExpanded = selectedType != null;
                    serializedObject.ApplyModifiedProperties();
                }
            }
        }

        private static string ShortMissingTypeName(string fullTypename)
        {
            if (string.IsNullOrWhiteSpace(fullTypename)) return "Unknown";
            int space = fullTypename.IndexOf(' ');
            string typePart = space >= 0 && space < fullTypename.Length - 1 ? fullTypename.Substring(space + 1) : fullTypename;
            int dot = typePart.LastIndexOf('.');
            return dot >= 0 && dot < typePart.Length - 1 ? typePart.Substring(dot + 1) : typePart;
        }
    }
}
