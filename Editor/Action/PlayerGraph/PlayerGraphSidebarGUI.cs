using System;
using System.Collections.Generic;
using CombatSample.ActionAuthoring;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

// Styles belong to this sidebar only. Leave the skin, other Inspectors and native input controls alone.
// Visual hierarchy aligns with ActionAsset Inspector / Action Details sections:
// https://www.foundations.unity.com/patterns/content-organization
internal static class PlayerGraphSidebarGUI
{
    private static GUIStyle _subheading, _bindingHeading, _routeDetail, _inset,
        _bannerTitle, _sectionBox, _sectionTitle;
    internal static GUIStyle Inset => _inset ??= new GUIStyle { padding = new RectOffset(8, 8, 8, 10) };
    internal static GUIStyle Subheading => _subheading ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };
    internal static GUIStyle BindingHeading => _bindingHeading ??= new GUIStyle(Subheading) { wordWrap = true };

    internal static float LabelWidth(GUIContent label) => Mathf.Ceil(EditorStyles.label.CalcSize(label).x) + 6f;
    internal readonly struct LabelWidthScope : IDisposable
    {
        private readonly float _previous;
        internal LabelWidthScope(float width) { _previous = EditorGUIUtility.labelWidth; EditorGUIUtility.labelWidth = width; }
        public void Dispose() => EditorGUIUtility.labelWidth = _previous;
    }

    // Unified solid low-saturation palette matching PlayerActionGraphView node titles and ActionDetails headers.
    internal static Color NodeHeaderColor(PlayerActionSet.NodeLayout node)
    {
        bool pro = EditorGUIUtility.isProSkin;
        if (node == null) return pro ? new Color(64f / 255f, 64f / 255f, 66f / 255f) : new Color(202f / 255f, 202f / 255f, 204f / 255f);
        if (node.kind == ActionSourceKind.Neutral) return pro ? new Color(46f / 255f, 92f / 255f, 78f / 255f) : new Color(154f / 255f, 198f / 255f, 184f / 255f);
        if (node.kind == ActionSourceKind.Any) return pro ? new Color(112f / 255f, 84f / 255f, 46f / 255f) : new Color(214f / 255f, 188f / 255f, 146f / 255f);
        if (node.action == null) return pro ? new Color(108f / 255f, 52f / 255f, 54f / 255f) : new Color(214f / 255f, 162f / 255f, 164f / 255f);
        if (node.action is ActionSequence) return pro ? new Color(78f / 255f, 62f / 255f, 102f / 255f) : new Color(184f / 255f, 170f / 255f, 210f / 255f);
        return pro ? new Color(52f / 255f, 74f / 255f, 98f / 255f) : new Color(164f / 255f, 188f / 255f, 214f / 255f);
    }

    internal static void DrawHeaderBanner(string title, Color headerColor)
    {
        bool pro = EditorGUIUtility.isProSkin;
        _bannerTitle ??= new GUIStyle(EditorStyles.boldLabel)
        {
            fontSize = 13,
            wordWrap = true,
            padding = new RectOffset(0, 0, 0, 0),
            normal = { textColor = pro ? new Color(234f / 255f, 234f / 255f, 236f / 255f) : new Color(30f / 255f, 30f / 255f, 32f / 255f) },
        };

        Rect rect = EditorGUILayout.BeginVertical();
        if (Event.current.type == EventType.Repaint)
        {
            Color border = pro ? new Color(32f / 255f, 32f / 255f, 32f / 255f) : new Color(146f / 255f, 146f / 255f, 146f / 255f);
            EditorGUI.DrawRect(rect, border);
            EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), headerColor);
        }
        GUILayout.Space(7f);
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(9f);
            GUILayout.Label(title, _bannerTitle, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
            GUILayout.Space(9f);
        }
        GUILayout.Space(7f);
        EditorGUILayout.EndVertical();
        GUILayout.Space(6f);
    }

    internal readonly struct SectionScope : IDisposable
    {
        internal SectionScope(string title)
        {
            bool pro = EditorGUIUtility.isProSkin;
            _sectionBox ??= new GUIStyle { padding = new RectOffset(10, 10, 9, 10), margin = new RectOffset(0, 0, 0, 6) };
            _sectionTitle ??= new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 13,
                padding = new RectOffset(0, 0, 0, 0),
                normal = { textColor = pro ? new Color(140f / 255f, 181f / 255f, 218f / 255f) : new Color(43f / 255f, 98f / 255f, 153f / 255f) },
            };

            Rect rect = EditorGUILayout.BeginVertical(_sectionBox);
            if (Event.current.type == EventType.Repaint)
            {
                Color border = pro ? new Color(32f / 255f, 32f / 255f, 32f / 255f) : new Color(146f / 255f, 146f / 255f, 146f / 255f);
                Color surface = pro ? new Color(64f / 255f, 64f / 255f, 64f / 255f) : new Color(205f / 255f, 205f / 255f, 205f / 255f);
                EditorGUI.DrawRect(rect, border);
                EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), surface);
            }
            if (!string.IsNullOrEmpty(title))
            {
                GUILayout.Label(title, _sectionTitle);
                GUILayout.Space(5f);
            }
        }

        public void Dispose()
        {
            EditorGUILayout.EndVertical();
        }
    }

    internal static ReorderableList CreateBindingList(List<PlayerActionGraphDocument.Link> links, bool incoming, Action<string> openBinding)
    {
        const float padding = 3f;
        float rowWidth = 0f;
        _routeDetail ??= new GUIStyle(EditorStyles.label) { fontSize = 12, wordWrap = false, clipping = TextClipping.Clip, padding = new RectOffset() };
        string Name(int i) => PlayerActionGraphView.NodeTitle(incoming ? links[i].source : links[i].target);
        float TitleHeight(GUIContent name, float width) => width > 0
            ? Mathf.Max(EditorGUIUtility.singleLineHeight, BindingHeading.CalcHeight(name, width))
            : EditorGUIUtility.singleLineHeight;

        return new ReorderableList(links, typeof(PlayerActionGraphDocument.Link), false, true, false, false)
        {
            footerHeight = 0f,
            elementHeight = EditorGUIUtility.singleLineHeight,
            drawHeaderCallback = rect =>
            {
                // Native rows have the same inset as the header, plus the one-point border on each side.
                if (Event.current.type == EventType.Repaint) rowWidth = rect.width - 2f;
                EditorGUI.LabelField(rect, incoming ? "Incoming Bindings" : "Outgoing Bindings");
            },
            elementHeightCallback = i => padding * 2 + TitleHeight(new GUIContent(Name(i)), rowWidth) + EditorGUIUtility.singleLineHeight,
            drawElementCallback = (rect, i, _, _) =>
            {
                string summary = PlayerActionGraphView.Summary(links[i].binding);
                var name = new GUIContent(Name(i));
                name.tooltip = name.text + "\n" + summary;
                EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
                rect.y += padding;
                rect.height = TitleHeight(name, rect.width);
                GUI.Label(rect, name, BindingHeading);
                rect.y += rect.height;
                rect.height = EditorGUIUtility.singleLineHeight;
                GUI.Label(rect, DetailCaption(summary, name.tooltip, rect.width), _routeDetail);
            },
            onSelectCallback = list =>
            {
                if (list.index >= 0 && list.index < links.Count) openBinding(links[list.index].binding.Id);
            }
        };
    }

    private static GUIContent DetailCaption(string text, string tooltip, float width)
    {
        var content = new GUIContent(text, tooltip);
        if (Event.current.type != EventType.Repaint || _routeDetail.CalcSize(content).x <= width) return content;
        // Prefer whole facts over clipping half a word. Keep the full description on hover.
        int end = text.Length, omitted = 0;
        while ((end = text.LastIndexOf(" + ", end - 1, StringComparison.Ordinal)) > 0)
        {
            content.text = text.Substring(0, end) + "  +" + ++omitted;
            if (_routeDetail.CalcSize(content).x <= width) return content;
        }
        int low = 0, high = text.Length;
        while (low < high)
        {
            int n = (low + high + 1) / 2;
            content.text = text.Substring(0, n) + "…";
            if (_routeDetail.CalcSize(content).x <= width) low = n; else high = n - 1;
        }
        content.text = text.Substring(0, low) + "…";
        return content;
    }
}
