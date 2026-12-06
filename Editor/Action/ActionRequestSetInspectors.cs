using System.Collections.Generic;
using CombatSample.ActionAuthoring;
using CombatSample.Tags;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

[CustomEditor(typeof(PlayerActionSet))]
internal sealed class PlayerActionSetInspector : Editor
{
    public override void OnInspectorGUI()
    {
        var set = (PlayerActionSet)target;
        EditorGUILayout.LabelField("Player Bindings", set.Bindings.Count.ToString());
        if (GUILayout.Button("Open Player Action Graph")) PlayerActionGraphWindow.OpenAsset(set.GetInstanceID(), 0);
    }
}

[CustomEditor(typeof(ActionTriggerSet))]
internal sealed class ActionTriggerSetInspector : Editor
{
    private SerializedProperty _rules;
    private ReorderableList _ruleList;
    private GUIStyle _rulesTitle;
    private GUIStyle _sectionBox;

    private void OnEnable()
    {
        CombatSample.Tags.Editor.TagReferencePropertyDrawer.EnsureTagCatalogLoaded();
        _rules = serializedObject.FindProperty("_rules");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        bool pro = EditorGUIUtility.isProSkin;
        _sectionBox ??= new GUIStyle { padding = new RectOffset(10, 10, 9, 10), margin = new RectOffset(0, 0, 4, 6) };
        _rulesTitle ??= new GUIStyle(EditorStyles.boldLabel)
        {
            fontSize = 14,
            normal = { textColor = pro ? new Color(140f / 255f, 181f / 255f, 218f / 255f) : new Color(43f / 255f, 98f / 255f, 153f / 255f) },
        };

        Rect cardRect = EditorGUILayout.BeginVertical(_sectionBox);
        if (Event.current.type == EventType.Repaint)
        {
            Color border = pro ? new Color(32f / 255f, 32f / 255f, 32f / 255f) : new Color(146f / 255f, 146f / 255f, 146f / 255f);
            Color surface = pro ? new Color(64f / 255f, 64f / 255f, 64f / 255f) : new Color(205f / 255f, 205f / 255f, 205f / 255f);
            EditorGUI.DrawRect(cardRect, border);
            EditorGUI.DrawRect(new Rect(cardRect.x + 1f, cardRect.y + 1f, cardRect.width - 2f, cardRect.height - 2f), surface);
        }

        var header = EditorGUILayout.GetControlRect(false, Mathf.Max(EditorGUIUtility.singleLineHeight, _rulesTitle.lineHeight + 2f));
        var size = new Rect(header.xMax - 48f, header.center.y - EditorGUIUtility.singleLineHeight / 2f, 48f, EditorGUIUtility.singleLineHeight);
        header.xMax = size.xMin;
        EditorGUI.LabelField(header, _rules.displayName, _rulesTitle);
        EditorGUI.BeginChangeCheck();
        EditorGUI.PropertyField(size, _rules.FindPropertyRelative("Array.size"), GUIContent.none);
        if (EditorGUI.EndChangeCheck() || _ruleList == null)
            _ruleList = CreateList();
        GUILayout.Space(4f);
        _ruleList.DoLayoutList();
        EditorGUILayout.EndVertical();
        serializedObject.ApplyModifiedProperties();
    }

    private ReorderableList CreateList() => new ReorderableList(serializedObject, _rules, true, false, true, true)
    {
        headerHeight = 0f,
        elementHeightCallback = i => EditorGUI.GetPropertyHeight(_rules.GetArrayElementAtIndex(i), true),
        drawElementCallback = (rect, i, _, _) =>
        {
            EditorGUI.PropertyField(rect, _rules.GetArrayElementAtIndex(i), true);
            if (Event.current.type == EventType.Repaint && i < _rules.arraySize - 1)
            {
                Color divider = EditorGUIUtility.isProSkin
                    ? new Color(1f, 1f, 1f, 0.08f)
                    : new Color(0f, 0f, 0f, 0.10f);
                EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), divider);
            }
        },
        onAddCallback = _ => AddRule()
    };

    private void AddRule()
    {
        if (this == null || target == null) return;
        serializedObject.ApplyModifiedProperties();
        serializedObject.Update();
        int index = _rules.arraySize++;
        var entry = _rules.GetArrayElementAtIndex(index);
        entry.boxedValue = new ActionTriggerRule
        {
            sourceKind = ActionSourceKind.Neutral,
            eventTag = new TagReference()
        };
        entry.isExpanded = true;
        serializedObject.ApplyModifiedProperties();
        _ruleList = CreateList();
        _ruleList.index = index;
        Repaint();
    }
}

[CustomPropertyDrawer(typeof(ActionTriggerRule))]
internal sealed class ActionTriggerRuleDrawer : PropertyDrawer
{
    private const float TopPadding = 4f;
    private const float BottomPaddingCollapsed = 4f;
    private const float BottomPaddingExpanded = 8f;

    private static IEnumerable<SerializedProperty> Fields(SerializedProperty rule)
    {
        yield return rule.FindPropertyRelative("eventTag");
        var source = rule.FindPropertyRelative("sourceKind");
        yield return source;
        if ((ActionSourceKind)source.intValue == ActionSourceKind.Action)
            yield return rule.FindPropertyRelative("sourceAction");
        yield return rule.FindPropertyRelative("targetAction");
    }

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        float height = TopPadding + EditorGUIUtility.singleLineHeight;
        if (property.isExpanded)
        {
            foreach (var field in Fields(property))
                height += EditorGUIUtility.standardVerticalSpacing + EditorGUI.GetPropertyHeight(field, true);
            height += EditorGUIUtility.standardVerticalSpacing + EditorGUIUtility.singleLineHeight + BottomPaddingExpanded;
        }
        else
        {
            height += EditorGUIUtility.singleLineHeight + BottomPaddingCollapsed;
        }
        return height;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        using var scope = new EditorGUI.PropertyScope(position, label, property);
        var row = new Rect(position.x, position.y + TopPadding, position.width, EditorGUIUtility.singleLineHeight);
        DrawRuleHeader(row, property);
        if (!property.isExpanded) return;
        using var indent = new EditorGUI.IndentLevelScope();
        ActionAsset targetAsset = null;
        foreach (var field in Fields(property))
        {
            row.y += row.height + EditorGUIUtility.standardVerticalSpacing;
            row.height = EditorGUI.GetPropertyHeight(field, true);
            EditorGUI.PropertyField(row, field, true);
            if (field.name == "targetAction")
                targetAsset = field.objectReferenceValue as ActionAsset;
        }

        row.y += row.height + EditorGUIUtility.standardVerticalSpacing;
        row.height = EditorGUIUtility.singleLineHeight;
        Rect buttonRect = EditorGUI.IndentedRect(row);
        using (new EditorGUI.DisabledScope(targetAsset == null))
        {
            if (GUI.Button(buttonRect, "Open Action Timeline"))
                ActionAssetOpenHandler.Open(targetAsset);
        }
    }

    private static void DrawRuleHeader(Rect row, SerializedProperty property)
    {
        var rule = (ActionTriggerRule)property.boxedValue;
        string source = rule.sourceKind == ActionSourceKind.Action
            ? (rule.sourceAction != null ? rule.sourceAction.name : "Unassigned Source")
            : rule.sourceKind.ToString();
        string trigger = rule.eventTag?.GetTag()?.FullTagName ?? "Unassigned Event Tag";
        string targetName = rule.targetAction != null ? rule.targetAction.name : "Unassigned Target";
        string sourceLine = $"Source: {source}";
        var tooltip = $"{trigger} → {targetName}\n{sourceLine}";

        var foldout = row;
        // Keep the arrow clear of the list's drag handle.
        if (EditorGUIUtility.hierarchyMode) foldout.xMin += EditorStyles.foldout.padding.left - EditorStyles.label.padding.left;
        property.isExpanded = EditorGUI.Foldout(foldout, property.isExpanded, GUIContent.none, true);

        var text = EditorGUI.IndentedRect(row);
        text.xMin += EditorStyles.foldout.padding.left;
        var triggerLabel = new GUIContent(trigger, tooltip);
        var targetLabel = new GUIContent($"→ {targetName}", tooltip);
        float targetWidth = Mathf.Min(EditorStyles.boldLabel.CalcSize(targetLabel).x, text.width * 0.5f);
        var first = text;
        first.width = Mathf.Min(EditorStyles.boldLabel.CalcSize(triggerLabel).x, Mathf.Max(0f, text.width - targetWidth - 4f));
        GUI.Label(first, triggerLabel, EditorStyles.boldLabel);
        var last = text;
        last.xMin = first.xMax + 4f;
        GUI.Label(last, targetLabel, EditorStyles.boldLabel);
        if (!property.isExpanded)
        {
            text.y += row.height;
            if (GUI.Button(text, new GUIContent(sourceLine, tooltip), EditorStyles.miniLabel))
            {
                property.isExpanded = true;
                GUI.changed = true;
            }
        }
    }
}
