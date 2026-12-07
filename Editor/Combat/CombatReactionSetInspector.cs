using CombatSample.ActionAuthoring;
using CombatSample.Tags;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

[CustomEditor(typeof(CombatReactionSet))]
internal sealed class CombatReactionSetInspector : Editor
{
    private SerializedProperty _rules;
    private ReorderableList _list;

    private void OnEnable()
    {
        CombatSample.Tags.Editor.TagReferencePropertyDrawer.EnsureTagCatalogLoaded();
        _rules = serializedObject.FindProperty("_rules");
        _list = new ReorderableList(serializedObject, _rules, true, true, true, true)
        {
            drawHeaderCallback = rect => EditorGUI.LabelField(rect, "Reactions (first match wins)"),
            elementHeightCallback = i => EditorGUI.GetPropertyHeight(_rules.GetArrayElementAtIndex(i), true)
                + 2f * EditorGUIUtility.standardVerticalSpacing,
            drawElementCallback = (rect, i, active, focused) =>
            {
                rect.xMin += 12f;
                rect.y += EditorGUIUtility.standardVerticalSpacing;
                rect.height = EditorGUI.GetPropertyHeight(_rules.GetArrayElementAtIndex(i), true);
                EditorGUI.PropertyField(rect, _rules.GetArrayElementAtIndex(i), true);
            },
            onAddCallback = list =>
            {
                int index = _rules.arraySize++;
                var entry = _rules.GetArrayElementAtIndex(index);
                entry.boxedValue = new CombatReactionRule();
                entry.isExpanded = true;
                list.index = index;
                serializedObject.ApplyModifiedProperties();
            }
        };
        Undo.undoRedoPerformed += Repaint;
    }

    private void OnDisable() => Undo.undoRedoPerformed -= Repaint;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        _list.DoLayoutList();
        serializedObject.ApplyModifiedProperties();
    }
}

[CustomPropertyDrawer(typeof(CombatReactionRule))]
internal sealed class CombatReactionRuleDrawer : PropertyDrawer
{
    private readonly ActionConditionListDrawers _conditionLists = new ActionConditionListDrawers();

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        float height = EditorGUIUtility.singleLineHeight;
        if (!property.isExpanded) return height;
        height += EditorGUI.GetPropertyHeight(property.FindPropertyRelative("reactionTag"), true);
        height += EditorGUI.GetPropertyHeight(property.FindPropertyRelative("targetAction"), true);
        var conditions = property.FindPropertyRelative("conditions");
        height += _conditionLists.For(conditions).GetHeight(conditions);
        return height + EditorGUIUtility.singleLineHeight + 4f * EditorGUIUtility.standardVerticalSpacing;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        using var scope = new EditorGUI.PropertyScope(position, label, property);
        var tag = property.FindPropertyRelative("reactionTag");
        var target = property.FindPropertyRelative("targetAction");
        int tagId = tag.FindPropertyRelative("TagId").intValue;
        string tagName = tag.hasMultipleDifferentValues ? "Mixed Tags" :
            tagId == 0 ? "Any" : Tag.GetTagFromId(tagId)?.FullTagName ?? $"Missing Tag ({tagId})";
        string targetName = target.hasMultipleDifferentValues ? "Mixed Actions" :
            target.objectReferenceValue != null ? target.objectReferenceValue.name : "Unassigned Action";
        var row = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
        property.isExpanded = EditorGUI.Foldout(row, property.isExpanded,
            new GUIContent($"{tagName} → {targetName}"), true);
        if (!property.isExpanded) return;
        using var indent = new EditorGUI.IndentLevelScope();
        DrawField(ref row, tag);
        DrawField(ref row, target);
        var conditions = property.FindPropertyRelative("conditions");
        var list = _conditionLists.For(conditions);
        row.y += row.height + EditorGUIUtility.standardVerticalSpacing;
        row.height = list.GetHeight(conditions);
        list.Draw(EditorGUI.IndentedRect(row), conditions, "Conditions");
        row.y += row.height + EditorGUIUtility.standardVerticalSpacing;
        row.height = EditorGUIUtility.singleLineHeight;
        using (new EditorGUI.DisabledScope(target.hasMultipleDifferentValues || target.objectReferenceValue == null))
            if (GUI.Button(EditorGUI.IndentedRect(row), "Open Action Timeline"))
                ActionAssetOpenHandler.Open((ActionAsset)target.objectReferenceValue);
    }

    private static void DrawField(ref Rect row, SerializedProperty field)
    {
        row.y += row.height + EditorGUIUtility.standardVerticalSpacing;
        row.height = EditorGUI.GetPropertyHeight(field, true);
        EditorGUI.PropertyField(row, field, true);
    }
}
