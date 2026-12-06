using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

// Native Inspector fields under ActorLocomotion's three Header groups, always visible (no foldouts).
// Both Inspector backends use Unity's own property controls and skin/spacing.
// https://docs.unity3d.com/2022.3/Documentation/ScriptReference/PropertyDrawer.html
[CustomPropertyDrawer(typeof(LocomotionMovementConfig))]
[CustomPropertyDrawer(typeof(LocomotionStrafeConfig))]
[CustomPropertyDrawer(typeof(LocomotionAirConfig))]
public sealed class LocomotionMovementConfigDrawer : PropertyDrawer
{
    public override VisualElement CreatePropertyGUI(SerializedProperty property)
    {
        var root = new VisualElement();
        foreach (var child in Children(property)) root.Add(new PropertyField(child));
        return root;
    }

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        float height = 0f;
        foreach (var child in Children(property))
            height += EditorGUI.GetPropertyHeight(child) + EditorGUIUtility.standardVerticalSpacing;
        return Mathf.Max(0f, height - EditorGUIUtility.standardVerticalSpacing);
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);
        foreach (var child in Children(property))
        {
            position.height = EditorGUI.GetPropertyHeight(child);
            EditorGUI.PropertyField(position, child);
            position.y += position.height + EditorGUIUtility.standardVerticalSpacing;
        }
        EditorGUI.EndProperty();
    }

    private static IEnumerable<SerializedProperty> Children(SerializedProperty property)
    {
        var child = property.Copy();
        var end = child.GetEndProperty();
        if (!child.NextVisible(true)) yield break;
        do
        {
            if (SerializedProperty.EqualContents(child, end)) yield break;
            yield return child.Copy();
        } while (child.NextVisible(false));
    }
}
