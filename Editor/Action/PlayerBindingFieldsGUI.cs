using System;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

[CustomPropertyDrawer(typeof(PlayerActionInputState))]
internal sealed class PlayerActionInputStateDrawer : PropertyDrawer
{
    private static readonly GUIContent Held = new("Held", "Unchecked requires the button not to be held.");
    private static readonly GUIContent Minimum = new("Minimum Hold (s)", "Minimum real time the button must have been held.");
    private static bool IsDirection(SerializedProperty p) => p.FindPropertyRelative("type").intValue == (int)InputStateType.Direction;
    public override float GetPropertyHeight(SerializedProperty p, GUIContent label)
    {
        int lines = IsDirection(p) ? 2 : 3;
        return lines * EditorGUIUtility.singleLineHeight + (lines - 1) * EditorGUIUtility.standardVerticalSpacing;
    }
    public override void OnGUI(Rect position, SerializedProperty p, GUIContent label)
    {
        using var scope = new EditorGUI.PropertyScope(position, label, p);
        var row = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
        float stride = row.height + EditorGUIUtility.standardVerticalSpacing;
        EditorGUI.PropertyField(row, p.FindPropertyRelative("type"), new GUIContent("Type"));
        row.y += stride;
        if (IsDirection(p))
        {
            EditorGUI.PropertyField(row, p.FindPropertyRelative("direction"), new GUIContent("Direction"));
            return;
        }
        EditorGUI.PropertyField(row, p.FindPropertyRelative("button"));
        row.y += stride;
        var held = p.FindPropertyRelative("held");
        float labelWidth = PlayerGraphSidebarGUI.LabelWidth(Held);
        var toggle = new Rect(row.x, row.y, labelWidth + 18f, row.height);
        using (new PlayerGraphSidebarGUI.LabelWidthScope(labelWidth)) EditorGUI.PropertyField(toggle, held, Held);
        if (!held.boolValue) return; // Inactive, not reset: retain the author's duration.
        row.xMin = toggle.xMax + 12f;
        using var durationWidth = new PlayerGraphSidebarGUI.LabelWidthScope(PlayerGraphSidebarGUI.LabelWidth(Minimum));
        EditorGUI.PropertyField(row, p.FindPropertyRelative("minimumHoldSeconds"), Minimum);
    }
}

/// <summary>Three independently editable lists for the selected binding.</summary>
internal sealed class PlayerBindingFieldsGUI
{
    private readonly ReorderableList _steps, _states;
    private readonly SerializedProperty _conditions;
    private readonly ActionAuthoringListGUI _conditionList;
    private const float SectionGap = 4f;
    private readonly SerializedProperty _time;
    private static readonly GUIContent SequenceTime = new("Max Sequence Time (s)", "Maximum elapsed time between the first and last event.");
    private static float Gap => EditorGUIUtility.standardVerticalSpacing;

    internal PlayerBindingFieldsGUI(SerializedProperty binding)
    {
        var input = binding.FindPropertyRelative("input");
        _time = input.FindPropertyRelative("maxSequenceTime");
        _steps = List(input.FindPropertyRelative("clips"), "Sequence");
        _steps.elementHeightCallback = i => InputEventClipDrawer.FieldsHeight(Element(_steps, i), true) + 2 * Gap;
        _steps.drawElementCallback = (r, i, _, _) =>
        {
            r.y += Gap;
            InputEventClipDrawer.DrawFields(r, Element(_steps, i), pairButtonAndEvent: true);
        };
        var owner = (PlayerActionSet)binding.serializedObject.targetObject;
        string id = binding.FindPropertyRelative("_id").stringValue;
        _steps.onAddCallback = l => Append(l, new InputEventClip());
        _states = List(input.FindPropertyRelative("states"), "State");
        _states.elementHeightCallback = i => EditorGUI.GetPropertyHeight(Element(_states, i), true) + 2 * Gap;
        _states.drawElementCallback = (r, i, _, _) => { r.y += Gap; EditorGUI.PropertyField(r, Element(_states, i), GUIContent.none, true); };
        _states.onAddCallback = l => Append(l, new PlayerActionInputState { held = true });

        _conditions = binding.FindPropertyRelative("conditions");
        _conditionList = new ActionAuthoringListGUI(typeof(ActionCondition), source =>
        {
            int index = owner.EditorBindings.FindIndex(entry => entry?.Id == id);
            return index < 0 ? null : source.FindProperty("_bindings").GetArrayElementAtIndex(index).FindPropertyRelative("conditions");
        });
    }

    internal void Draw()
    {
        using (new PlayerGraphSidebarGUI.SectionScope("Input Criteria"))
        {
            using (new PlayerGraphSidebarGUI.LabelWidthScope(PlayerGraphSidebarGUI.LabelWidth(SequenceTime)))
                EditorGUILayout.PropertyField(_time, SequenceTime);
            EditorGUILayout.Space(SectionGap);
            _steps.DoLayoutList();
            EditorGUILayout.Space(6f);
            _states.DoLayoutList();
        }
        using (new PlayerGraphSidebarGUI.SectionScope("Gameplay Conditions"))
        {
            _conditionList.Draw(_conditions, "Condition");
        }
    }

    private static ReorderableList List(SerializedProperty array, string title) =>
        new ReorderableList(array.serializedObject, array, true, true, true, true)
        {
            drawHeaderCallback = rect => EditorGUI.LabelField(rect, title)
        };

    private static SerializedProperty Element(ReorderableList l, int i) => l.serializedProperty.GetArrayElementAtIndex(i);
    private static void Append(ReorderableList l, object value)
    {
        int i = l.serializedProperty.arraySize++;
        Element(l, i).boxedValue = value;
        l.index = i;
    }
}
