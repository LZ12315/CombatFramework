#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomPropertyDrawer(typeof(InputEventClip))]
public sealed class InputEventClipDrawer : PropertyDrawer
{
    private static readonly GUIContent[] Categories = { new GUIContent("Button"), new GUIContent("Direction") };
    private static readonly GUIContent[] Edges = { new GUIContent("Pressed"), new GUIContent("Released") };
    private static readonly int[] EdgeValues = { (int)InputEventType.ButtonPressed, (int)InputEventType.ButtonReleased };
    private static readonly GUIContent[] Buttons =
    {
        new GUIContent("Not Selected"), new GUIContent("Dodge"), new GUIContent("Defence (not mapped)"), new GUIContent("Light Attack"),
        new GUIContent("Heavy Attack"), new GUIContent("Jump"), new GUIContent("Lock"),
    };
    private static readonly int[] ButtonValues =
    {
        (int)Enums.InputButton.None, (int)Enums.InputButton.Dodge, (int)Enums.InputButton.Defence,
        (int)Enums.InputButton.LightAttack, (int)Enums.InputButton.HeavyAttack,
        (int)Enums.InputButton.Jump, (int)Enums.InputButton.Lock,
    };
    private static readonly GUIContent[] Directions =
    {
        new GUIContent("Return to Center"), new GUIContent("Enter Forward"), new GUIContent("Enter Back"), new GUIContent("Enter Left"), new GUIContent("Enter Right"),
    };
    private static readonly int[] DirectionValues =
    {
        (int)InputDirection.Neutral, (int)InputDirection.Forward, (int)InputDirection.Back,
        (int)InputDirection.Left, (int)InputDirection.Right,
    };

    private static int Category(int type) => type == (int)InputEventType.DirectionEntered ? 1
        : type == (int)InputEventType.ButtonPressed || type == (int)InputEventType.ButtonReleased ? 0 : -1;

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        int category = Category(property.FindPropertyRelative(nameof(InputEventClip.type)).intValue);
        int rows = !property.isExpanded ? 1 : category == 0 ? 4 : category == 1 ? 3 : 2;
        return rows * EditorGUIUtility.singleLineHeight + (rows - 1) * EditorGUIUtility.standardVerticalSpacing;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);
        var row = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
        property.isExpanded = EditorGUI.Foldout(row, property.isExpanded, StepLabel(property), true);
        if (property.isExpanded)
        {
            int indent = EditorGUI.indentLevel;
            try
            {
                EditorGUI.indentLevel++;
                Next(ref row);
                DrawFields(row, property, pairButtonAndEvent: false);
            }
            finally { EditorGUI.indentLevel = indent; }
        }
        EditorGUI.EndProperty();
    }

    internal static float FieldsHeight(SerializedProperty property, bool pairButtonAndEvent)
    {
        int category = Category(property.FindPropertyRelative(nameof(InputEventClip.type)).intValue);
        int rows = category < 0 ? 1 : category == 0 && !pairButtonAndEvent ? 3 : 2;
        return rows * EditorGUIUtility.singleLineHeight + (rows - 1) * EditorGUIUtility.standardVerticalSpacing;
    }

    // Reuse the same value mappings and category-change semantics in the standalone graph panel.
    internal static void DrawFields(Rect row, SerializedProperty property, bool pairButtonAndEvent)
    {
        row.height = EditorGUIUtility.singleLineHeight;
        var type = property.FindPropertyRelative(nameof(InputEventClip.type));
        int category = Category(type.intValue);
        EditorGUI.BeginChangeCheck();
        int selected = EditorGUI.Popup(row, new GUIContent("Input Category"), category, Categories);
        if (EditorGUI.EndChangeCheck())
        {
            category = selected;
            type.intValue = selected == 1 ? (int)InputEventType.DirectionEntered : (int)InputEventType.ButtonPressed;
        }
        Next(ref row);
        if (category == 1)
            DrawChoice(row, property.FindPropertyRelative(nameof(InputEventClip.direction)), "Operation", Directions, DirectionValues);
        else if (category == 0)
        {
            var button = property.FindPropertyRelative(nameof(InputEventClip.button));
            if (!pairButtonAndEvent)
            {
                DrawChoice(row, button, "Button", Buttons, ButtonValues);
                Next(ref row);
                DrawChoice(row, type, "Event", Edges, EdgeValues);
            }
            else
            {
                // At narrow widths the category above already identifies the operation. Give both values room.
                Rect fields = row.width - EditorGUIUtility.labelWidth >= 162f
                    ? EditorGUI.PrefixLabel(row, new GUIContent("Button / Event")) : row;
                float gap = 4f;
                float eventWidth = Mathf.Max(0f, fields.width - gap) * 0.42f;
                Rect buttonRect = fields;
                buttonRect.xMax -= eventWidth + gap;
                Rect eventRect = fields;
                eventRect.xMin = buttonRect.xMax + gap;
                int indent = EditorGUI.indentLevel;
                try
                {
                    EditorGUI.indentLevel = 0;
                    DrawChoice(buttonRect, button, string.Empty, Buttons, ButtonValues);
                    DrawChoice(eventRect, type, string.Empty, Edges, EdgeValues);
                }
                finally { EditorGUI.indentLevel = indent; }
            }
        }
    }

    private static GUIContent StepLabel(SerializedProperty property)
    {
        int type = property.FindPropertyRelative(nameof(InputEventClip.type)).intValue;
        string summary;
        if (type == (int)InputEventType.DirectionEntered)
            summary = ChoiceLabel(property.FindPropertyRelative(nameof(InputEventClip.direction)).intValue, Directions, DirectionValues, "Invalid Direction");
        else if (Category(type) == 0)
            summary = ChoiceLabel(property.FindPropertyRelative(nameof(InputEventClip.button)).intValue, Buttons, ButtonValues, "Invalid Button")
                + " " + Edges[type].text;
        else summary = "Select Input Category";
        return new GUIContent(summary, "Expand to configure this input. Directions represent entry events, not current held states.");
    }

    private static string ChoiceLabel(int value, GUIContent[] labels, int[] values, string invalid)
    {
        for (int i = 0; i < values.Length; i++) if (values[i] == value) return labels[i].text;
        return invalid;
    }

    private static void DrawChoice(Rect row, SerializedProperty property, string label, GUIContent[] labels, int[] values)
    {
        EditorGUI.BeginChangeCheck();
        int value = EditorGUI.IntPopup(row, new GUIContent(label), property.intValue, labels, values);
        if (EditorGUI.EndChangeCheck()) property.intValue = value;
    }

    private static void Next(ref Rect row) => row.y += row.height + EditorGUIUtility.standardVerticalSpacing;
}
#endif
