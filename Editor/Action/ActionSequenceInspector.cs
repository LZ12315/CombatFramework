using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UIElements;

[CustomEditor(typeof(ActionSequence))]
internal sealed class ActionSequenceInspector : ActionAssetInspector
{
    private ReorderableList _steps;
    private readonly ActionAuthoringListGUI _advanceConditions = new(typeof(ActionCondition));

    protected override string CancelRulesTitle => "Cancel Rules (Final Step)";

    protected override void OnUndoRedo()
    {
        _advanceConditions.Reset();
        base.OnUndoRedo();
    }

    public override VisualElement CreateInspectorGUI()
    {
        CombatSample.Tags.Editor.TagReferencePropertyDrawer.EnsureTagCatalogLoaded();
        var steps = serializedObject.FindProperty("_steps");
        _steps = new ReorderableList(serializedObject, steps, true, true, true, true)
        {
            drawHeaderCallback = rect => EditorGUI.LabelField(rect, "Steps"),
            drawElementCallback = DrawStepRow,
            onAddCallback = AddStep,
            index = steps.arraySize > 0 ? 0 : -1
        };
        return base.CreateInspectorGUI();
    }

    protected override void DrawTimelineSettings()
    {
        _steps.serializedProperty = serializedObject.FindProperty("_steps");
        _steps.DoLayoutList();
        if (_steps.count > 0)
        {
            _steps.index = Mathf.Clamp(_steps.index, 0, _steps.count - 1);
            GUILayout.Space(EditorGUIUtility.standardVerticalSpacing);
            DrawStep(_steps.serializedProperty.GetArrayElementAtIndex(_steps.index));
        }
        if (!((ActionSequence)target).TryValidate(out string problem))
            EditorGUILayout.HelpBox(problem, MessageType.Info);
    }

    private void AddStep(ReorderableList list)
    {
        serializedObject.ApplyModifiedProperties();
        var sequence = (ActionSequence)target;
        Undo.RecordObject(sequence, "Add Sequence Step");
        sequence.EditorSteps.Add(new ActionSequenceStep { name = $"Step {sequence.Steps.Count + 1}" });
        EditorUtility.SetDirty(sequence);
        serializedObject.Update();
        list.index = list.count - 1;
    }

    private void DrawStepRow(Rect rect, int index, bool active, bool focused)
    {
        var step = _steps.serializedProperty.GetArrayElementAtIndex(index);
        string name = step.FindPropertyRelative("name").stringValue;
        EditorGUI.LabelField(rect, new GUIContent(name, name));
    }

    private void DrawStep(SerializedProperty step)
    {
        EditorGUILayout.PropertyField(step.FindPropertyRelative("name"), new GUIContent("Step Name"));
        var source = new ActionTimelineSource((ActionSequence)target, step.FindPropertyRelative("_id").stringValue);
        DrawTimelineAccess(source, "Open Segment Timeline", "Segment Duration");
        GUILayout.Space(4f);
        var loop = step.FindPropertyRelative("loop");
        var early = step.FindPropertyRelative("allowEarlyAdvance");
        bool finalStep = _steps.index == _steps.count - 1;
        EditorGUI.BeginChangeCheck();
        EditorGUILayout.PropertyField(loop);
        if (EditorGUI.EndChangeCheck() && loop.boolValue && !finalStep) early.boolValue = true;
        using (new EditorGUI.DisabledScope(!finalStep && loop.boolValue && early.boolValue))
            EditorGUILayout.PropertyField(early, new GUIContent("Allow Early Advance",
                "End this step early when all advance conditions are met. The final step completes the sequence."));
        if (early.boolValue)
            _advanceConditions.Draw(step.FindPropertyRelative(nameof(ActionSequenceStep.advanceConditions)), "Advance Conditions");
    }
}
