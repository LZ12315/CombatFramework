using System.Linq;
using CombatSample.Tags.GameObjects;
using UnityEditor;
using UnityEngine;

namespace CombatSample.Tags.Editor
{
    [CustomEditor(typeof(GameplayTagComponent)), CanEditMultipleObjects]
    public sealed class GameplayTagComponentEditor : UnityEditor.Editor
    {
        private bool _expanded;
        private bool _fullHierarchy;
        private Vector2 _scroll;

        private void OnEnable()
        {
            _expanded = SessionState.GetBool("GameplayTags.InspectExpanded", true);
            _fullHierarchy = SessionState.GetBool("GameplayTags.InspectHierarchy", false);
        }

        public override bool RequiresConstantRepaint() =>
            EditorApplication.isPlaying && targets.Any(t => t != null && !EditorUtility.IsPersistent(t));

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            _expanded = EditorGUILayout.Foldout(_expanded, "Runtime Tags", true);
            SessionState.SetBool("GameplayTags.InspectExpanded", _expanded);
            if (!_expanded) return;
            if (GUILayout.Button("Open Tag Manager")) GameplayTagManagerWindow.Open();
            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("Configure initial tags above. Enter Play Mode to inspect active runtime tags and counts.", MessageType.Info);
                return;
            }
            if (targets.All(t => t == null || EditorUtility.IsPersistent(t)))
            {
                EditorGUILayout.HelpBox("Selected object is a prefab asset. Select a scene instance in Play Mode to inspect runtime tags.", MessageType.Info);
                return;
            }
            _fullHierarchy = EditorGUILayout.ToggleLeft("Show Full Hierarchy", _fullHierarchy);
            SessionState.SetBool("GameplayTags.InspectHierarchy", _fullHierarchy);
            using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll, GUILayout.MaxHeight(250)))
            {
                _scroll = scroll.scrollPosition;
                foreach (GameplayTagComponent component in targets)
                {
                    if (component == null) continue;
                    if (targets.Length > 1) EditorGUILayout.LabelField(component.name, EditorStyles.boldLabel);
                    if (EditorUtility.IsPersistent(component))
                    {
                        EditorGUILayout.LabelField("Prefab asset has no runtime container", EditorStyles.miniLabel);
                        continue;
                    }
                    // Read-only lookup so inspecting an object never registers it into global queries.
                    if (!GameObjectTagExtensions.TryGetContainer(component.gameObject, out TagContainer container) || container.Tags.Count == 0)
                    {
                        EditorGUILayout.LabelField("No active tags", EditorStyles.miniLabel);
                        continue;
                    }
                    var tags = container.Tags.Where(tag => _fullHierarchy || container.IsLeafTagInContainer(tag))
                        .OrderBy(tag => tag.FullTagName, System.StringComparer.Ordinal).ToArray();
                    if (tags.Length == 0) EditorGUILayout.LabelField("No active tags", EditorStyles.miniLabel);
                    foreach (Tag tag in tags)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.SelectableLabel(tag.FullTagName, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                            GUILayout.Label(new GUIContent(tag.Id.ToString(), "Stable Tag ID"), GUILayout.Width(86));
                            GUILayout.Label(new GUIContent("× " + container.GetTagCount(tag), "Active tag count"), GUILayout.Width(40));
                        }
                    }
                }
            }
        }
    }
}
