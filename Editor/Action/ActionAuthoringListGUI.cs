#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using CombatSample.Serialization.Editor;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditorInternal;
using UnityEngine;

/// <summary>Native lists shared by the graph sidebar and Action inspectors.</summary>
internal sealed class ActionAuthoringListGUI
{
    private readonly Type _elementType;
    private readonly Func<SerializedObject, SerializedProperty> _findListForAdd;
    private ReorderableList _list;
    private SerializedObject _source;
    private string _path;
    private string _title;
    private int _revision = -1;
    private bool IsConditionList => _elementType == typeof(ActionCondition);
    private static float Gap => EditorGUIUtility.standardVerticalSpacing;
    private static float Line => EditorGUIUtility.singleLineHeight;

    internal ActionAuthoringListGUI(Type elementType = null, Func<SerializedObject, SerializedProperty> findListForAdd = null)
    {
        _elementType = elementType ?? typeof(CancelRule);
        _findListForAdd = findListForAdd;
    }

    internal void Reset() => _list = null;

    private void Prepare(SerializedProperty property)
    {
        if (_list == null || _source != property.serializedObject || _path != property.propertyPath ||
            _revision != AuthoringListClipboard.Revision)
        {
            int selected = _list != null && _source == property.serializedObject && _path == property.propertyPath ? _list.index : -1;
            _source = property.serializedObject;
            _path = property.propertyPath;
            _revision = AuthoringListClipboard.Revision;
            _list = CreateList(property);
            _list.index = Mathf.Min(selected, property.arraySize - 1);
        }
        else
            _list.serializedProperty = property;
    }

    internal float GetHeight(SerializedProperty property)
    {
        Prepare(property);
        return _list.GetHeight();
    }

    internal void Draw(SerializedProperty property, string title)
    {
        var rect = EditorGUILayout.GetControlRect(false, GetHeight(property));
        Draw(rect, property, title);
    }

    internal void Draw(Rect rect, SerializedProperty property, string title)
    {
        Prepare(property);
        _title = title;
        int indent = EditorGUI.indentLevel;
        bool hierarchy = EditorGUIUtility.hierarchyMode;
        try
        {
            EditorGUI.indentLevel = 0;
            EditorGUIUtility.hierarchyMode = false;
            _list.DoList(rect);
        }
        finally
        {
            EditorGUI.indentLevel = indent;
            EditorGUIUtility.hierarchyMode = hierarchy;
        }
    }

    private ReorderableList CreateList(SerializedProperty property)
    {
        var list = new ReorderableList(property.serializedObject, property, true, true, true, true);
        list.drawHeaderCallback = rect =>
        {
            var array = list.serializedProperty;
            if (!AuthoringListClipboard.HandleHeader(rect, array, _elementType))
                EditorGUI.LabelField(rect, new GUIContent(_title, array.tooltip));
        };
        list.elementHeightCallback = i =>
        {
            var element = list.serializedProperty.GetArrayElementAtIndex(i);
            float height = IsConditionList ? ConditionHeight(element) : EditorGUI.GetPropertyHeight(element, true);
            return height + 2f * Gap;
        };
        list.drawElementCallback = (rect, i, _, _) =>
        {
            var array = list.serializedProperty;
            var element = array.GetArrayElementAtIndex(i);
            rect.yMin += Gap;
            rect.yMax -= Gap;
            var header = new Rect(rect.x, rect.y, rect.width, Line);
            if (Event.current.type == EventType.ContextClick && header.Contains(Event.current.mousePosition) &&
                AuthoringListClipboard.HandleMenu(header, array, _elementType, i, IsConditionList
                    ? menu => AddConditionTypes(menu, "Change Type/", array, i) : null))
                return;
            if (IsConditionList)
                DrawCondition(rect, array, i, element);
            else
            {
                rect.xMin += 12f;
                EditorGUI.PropertyField(rect, element, new GUIContent(ObjectNames.NicifyVariableName(_elementType.Name)), true);
            }
        };
        if (IsConditionList)
        {
            list.onAddDropdownCallback = (rect, current) =>
            {
                var menu = new GenericMenu();
                AddConditionTypes(menu, "", current.serializedProperty, -1);
                menu.DropDown(rect);
            };
        }
        else
        {
            list.onAddCallback = current =>
            {
                var array = current.serializedProperty;
                int index = array.arraySize++;
                var element = array.GetArrayElementAtIndex(index);
                element.boxedValue = Activator.CreateInstance(_elementType);
                element.isExpanded = true;
                current.index = index;
            };
        }
        return list;
    }

    private static float ConditionHeight(SerializedProperty element)
    {
        if (!element.isExpanded || element.managedReferenceValue is not ActionCondition condition) return Line;
        if (PropertyDrawerCache.TryGetPropertyDrawer(condition.GetType(), out var drawer))
            return Line + Gap + drawer.GetPropertyHeight(element, GUIContent.none);
        float height = Line;
        foreach (var child in element.GetChildProperties())
            height += Gap + EditorGUI.GetPropertyHeight(child, true);
        return height;
    }

    private void DrawCondition(Rect rect, SerializedProperty array, int index, SerializedProperty element)
    {
        var condition = element.managedReferenceValue as ActionCondition;
        bool hasCondition = condition != null;
        string fullTypename = element.managedReferenceFullTypename;
        bool missing = !hasCondition && !string.IsNullOrEmpty(fullTypename);

        const float foldoutWidth = 16f;
        const float headerGap = 4f;
        var header = new Rect(rect.x, rect.y, rect.width, Line);
        var typeRect = new Rect(header.x + foldoutWidth + headerGap, header.y, Mathf.Max(0f, header.width - foldoutWidth - headerGap), Line);
        if (hasCondition)
        {
            var foldoutRect = new Rect(header.x, header.y, foldoutWidth, Line);
            element.isExpanded = EditorGUI.Foldout(foldoutRect, element.isExpanded, GUIContent.none, false);
        }

        string title = hasCondition
            ? TypeMenuUtility.GetDisplayName(condition.GetType())
            : (missing ? "Missing Condition" : TypeMenuUtility.NullDisplayName);
        string tooltip = hasCondition
            ? $"{condition.GetType().FullName}\nClick to change type; right-click for clipboard actions."
            : (missing ? $"Condition type could not be resolved:\n{fullTypename}" : "Click to select a condition type.");

        Color previousBg = GUI.backgroundColor;
        if (missing)
        {
            GUI.backgroundColor = EditorGUIUtility.isProSkin
                ? new Color(1.0f, 0.54f, 0.56f, 1f)
                : new Color(0.95f, 0.71f, 0.72f, 1f);
        }
        bool clicked;
        try { clicked = EditorGUI.DropdownButton(typeRect, new GUIContent(title, tooltip), FocusType.Keyboard); }
        finally { GUI.backgroundColor = previousBg; }

        if (clicked)
            ShowConditionTypePopup(typeRect, array, index, condition?.GetType());

        if (!element.isExpanded || !hasCondition) return;

        // Align immediate fields with the type dropdown, matching EffectListGUI.
        var row = new Rect(typeRect.x, header.y, typeRect.width, Line);
        if (PropertyDrawerCache.TryGetPropertyDrawer(condition.GetType(), out var drawer))
        {
            row.y += row.height + Gap;
            row.height = drawer.GetPropertyHeight(element, GUIContent.none);
            drawer.OnGUI(row, element, GUIContent.none);
            return;
        }
        foreach (var child in element.GetChildProperties())
        {
            row.y += row.height + Gap;
            row.height = EditorGUI.GetPropertyHeight(child, true);
            EditorGUI.PropertyField(row, child, true);
        }
    }

    private void ShowConditionTypePopup(Rect anchor, SerializedProperty array, int index, Type currentType)
    {
        Action<Type> select = CreateConditionTypeSelector(array, index);
        var popup = new AdvancedTypePopup(TypeSearch.GetTypes(typeof(ActionCondition)), 13,
            new AdvancedDropdownState(), currentType, includeNull: false);
        popup.OnItemSelected += item => { if (item.Type != null) select(item.Type); };
        popup.Show(anchor);
    }

    private void AddConditionTypes(GenericMenu menu, string prefix, SerializedProperty array, int index)
    {
        Action<Type> select = CreateConditionTypeSelector(array, index);
        foreach (Type type in TypeSearch.GetTypes(typeof(ActionCondition)))
        {
            Type chosen = type;
            menu.AddItem(new GUIContent(prefix + TypeMenuUtility.GetDisplayName(chosen)), false, () => select(chosen));
        }
    }

    private Action<Type> CreateConditionTypeSelector(SerializedProperty array, int index)
    {
        var source = array.serializedObject;
        string path = array.propertyPath;
        var owner = source.targetObject;
        source.ApplyModifiedProperties();
        string observed = EditorJsonUtility.ToJson(owner);

        return type =>
        {
            if (type == null || !AuthoringListClipboard.CanWrite(owner)) return;
            // A binding can move while its menu is open. Other indexed paths must still refer to the original data.
            bool locateById = index < 0 && _findListForAdd != null;
            if (!locateById && !string.Equals(observed, EditorJsonUtility.ToJson(owner), StringComparison.Ordinal)) return;
            using var fresh = new SerializedObject(owner);
            var list = locateById ? _findListForAdd(fresh) : fresh.FindProperty(path);
            if (list == null || !list.isArray || index >= list.arraySize) return;
            int at = index < 0 ? list.arraySize++ : index;
            var element = list.GetArrayElementAtIndex(at);
            if (index < 0)
                element.managedReferenceValue = Activator.CreateInstance(type);
            else
                element.SetManagedReference(type);
            element.isExpanded = true;
            if (fresh.ApplyModifiedProperties() && owner is ActionAsset action && action == ActionEditorContext.Shared.CurrentAction?.Owner)
                ActionEditorContext.Shared.QueueBindingChange(ActionEditorContext.Shared.CurrentAction, ActionEditorChangeFlags.Content);
            if (_list != null && ReferenceEquals(_source, source) && _path == list.propertyPath)
                _list.index = at;
            AuthoringListClipboard.InvalidateViews();
        };
    }
}

/// <summary>Keeps each nested cancel rule condition list bound to its serialized property.</summary>
internal sealed class ActionConditionListDrawers
{
    private readonly Dictionary<string, ActionAuthoringListGUI> _lists = new Dictionary<string, ActionAuthoringListGUI>();

    internal ActionAuthoringListGUI For(SerializedProperty property)
    {
        string key = property.serializedObject.targetObject.GetInstanceID() + ":" + property.propertyPath;
        if (!_lists.TryGetValue(key, out ActionAuthoringListGUI list))
            _lists.Add(key, list = new ActionAuthoringListGUI(typeof(ActionCondition)));
        return list;
    }
}
#endif
