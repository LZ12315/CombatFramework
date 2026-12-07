using CombatSample.ActionAuthoring;
using UnityEditor;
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
