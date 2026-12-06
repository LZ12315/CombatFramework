using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.UIElements;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UIElements;

namespace CombatSample.ActionAuthoring
{
    public sealed class PlayerActionGraphWindow : EditorWindow
    {
        [SerializeField] private PlayerActionSet _set;
        [SerializeField] private string _selection;
        [SerializeField] private Vector3 _pan, _zoom = Vector3.one;
        private PlayerActionGraphDocument _doc;
        private PlayerActionGraphView _graph;
        private ObjectField _picker;
        private SerializedObject _so;
        private PlayerBindingFieldsGUI _fields;
        private ReorderableList _incomingBindings, _outgoingBindings;
        private int _fieldIndex = -1, _version;
        private bool _queued;
        private Vector2 _scroll;

        [MenuItem("Tools/CombatSample/Player Action Graph")]
        public static void OpenWindow()
        {
            var w = GetWindow<PlayerActionGraphWindow>("Player Action Graph");
            if (Selection.activeObject is PlayerActionSet set) w.SetAsset(set);
        }

        [OnOpenAsset(2)]
        public static bool OpenAsset(int instanceID, int line)
        {
            if (EditorUtility.InstanceIDToObject(instanceID) is not PlayerActionSet set) return false;
            GetWindow<PlayerActionGraphWindow>("Player Action Graph").SetAsset(set);
            return true;
        }

        private void OnEnable()
        {
            minSize = new Vector2(780, 450);
            Undo.undoRedoPerformed += OnUndo;
        }
        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndo;
            _so?.Dispose(); _so = null; _graph = null; _doc = null; _fields = null; _queued = false;
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            var bar = new Toolbar();
            _picker = new ObjectField("Player Action Set") { objectType = typeof(PlayerActionSet), allowSceneObjects = false };
            _picker.style.flexGrow = 1;
            _picker.RegisterValueChangedCallback(e => SetAsset(e.newValue as PlayerActionSet));
            bar.Add(_picker);
            bar.Add(new ToolbarButton(() => _doc?.Save()) { text = "Save" });
            bar.Add(new ToolbarButton(() => _graph.FrameAll()) { text = "Frame All" });
            rootVisualElement.Add(bar);
            var split = new TwoPaneSplitView(1, 365, TwoPaneSplitViewOrientation.Horizontal);
            split.style.flexGrow = 1;
            _graph = new PlayerActionGraphView(Select, QueueRefresh);
            _graph.viewTransformChanged = g => { _pan = g.viewTransform.position; _zoom = g.viewTransform.scale; };
            split.Add(_graph);
            var sidebar = new IMGUIContainer(DrawSidebar);
            sidebar.style.minWidth = 280;
            split.Add(sidebar); rootVisualElement.Add(split);
            Refresh();
            if (_set == null) return;

            // GraphView restores its own selection and transform before the first layout.
            // Apply the serialized window state afterwards when reopening across a domain reload.
            var restoredSet = _set;
            var pan = _pan;
            var zoom = _zoom == Vector3.zero ? Vector3.one : _zoom;
            _graph.RegisterCallback<GeometryChangedEvent>(RestoreOnLayout);
            void RestoreOnLayout(GeometryChangedEvent evt)
            {
                var graph = (PlayerActionGraphView)evt.currentTarget;
                graph.UnregisterCallback<GeometryChangedEvent>(RestoreOnLayout);
                graph.schedule.Execute(() =>
                {
                    if (graph != _graph || _set != restoredSet) return;
                    if (graph.selection.Count == 0 && _selection != null)
                    {
                        var selected = graph.graphElements.ToList().Find(e => e.userData as string == _selection);
                        if (selected != null) graph.AddToSelection(selected);
                    }
                    graph.UpdateViewTransform(pan, zoom);
                });
            }
        }

        private void SetAsset(PlayerActionSet set)
        {
            bool changed = _set != set;
            if (changed)
            {
                _so?.Dispose(); _so = null; _doc = null; _fields = null; _selection = null;
                _set = set; _scroll = default; _pan = Vector3.zero; _zoom = Vector3.one;
            }
            Refresh();
            if (changed && set != null && _graph != null)
                _graph.schedule.Execute(() => { if (_set == set && _graph != null) _graph.FrameAll(); });
        }

        private void Select(string token)
        {
            if (_selection == token) return;
            _incomingBindings = _outgoingBindings = null;
            _selection = token; _fields = null; _scroll = default; Repaint();
        }
        private void OnUndo() { _fields = null; QueueRefresh(); }
        private void OnInspectorUpdate()
        {
            if (_doc != null && (_set == null || EditorUtility.GetDirtyCount(_set) != _version)) QueueRefresh();
        }
        private void QueueRefresh()
        {
            if (_queued || _graph == null) return;
            _queued = true;
            rootVisualElement.schedule.Execute(() => { _queued = false; if (this != null) Refresh(); });
        }
        private void Refresh()
        {
            if (_graph == null) return;
            _incomingBindings = _outgoingBindings = null;
            if (_set == null) { _doc = null; _fields = null; _so?.Dispose(); _so = null; }
            else
            {
                if (_doc == null) _doc = new PlayerActionGraphDocument(_set); else _doc.Refresh();
                _so ??= new SerializedObject(_set);
                _version = EditorUtility.GetDirtyCount(_set);
            }
            _picker.SetValueWithoutNotify(_set);
            _graph.Load(_doc, _selection);
            Repaint();
        }

        private void DrawSidebar()
        {
            float width = EditorGUIUtility.labelWidth;
            using var scroll = new EditorGUILayout.ScrollViewScope(_scroll);
            _scroll = scroll.scrollPosition;
            using var padding = new EditorGUILayout.VerticalScope(PlayerGraphSidebarGUI.Inset);
            try
            {
                EditorGUIUtility.labelWidth = 105;
                if (_doc?.Error != null) { EditorGUILayout.HelpBox(_doc.Error, MessageType.Error); return; }
                if (_set == null) { EditorGUILayout.LabelField("Open or select a Player Action Set.", EditorStyles.wordWrappedLabel); return; }
                if (_graph.selection.Count > 1) { EditorGUILayout.LabelField($"{_graph.selection.Count} elements selected"); return; }
                if (_selection?.StartsWith("b:", StringComparison.Ordinal) == true && _doc.FindLink(_selection.Substring(2)) is { } link)
                    DrawBinding(link);
                else if (_selection?.StartsWith("n:", StringComparison.Ordinal) == true && _doc.FindNode(_selection.Substring(2)) is { } node)
                    DrawNode(node);
                else EditorGUILayout.LabelField("Drag an Action asset onto the graph. Connect Bindings to Target, then select the connection to edit it.", EditorStyles.wordWrappedLabel);
            }
            finally { EditorGUIUtility.labelWidth = width; }
        }

        private void DrawBinding(PlayerActionGraphDocument.Link link)
        {
            var b = link.binding;
            int index = _set.EditorBindings.FindIndex(x => x?.Id == b.Id);
            if (index < 0) return;
            _so.UpdateIfRequiredOrScript();
            var item = _so.FindProperty("_bindings").GetArrayElementAtIndex(index);
            string source = PlayerActionGraphView.NodeTitle(link.source, "Unassigned Source");
            string target = PlayerActionGraphView.NodeTitle(link.target, "Unassigned Target");
            PlayerGraphSidebarGUI.DrawHeaderBanner($"{source} →\u00a0{target}", PlayerGraphSidebarGUI.NodeHeaderColor(link.source));
            if (_fields == null || _fieldIndex != index) { _fields = new PlayerBindingFieldsGUI(item); _fieldIndex = index; }
            _fields.Draw();
            if (_so.ApplyModifiedProperties()) QueueRefresh();
            if (b.ConfigurationError() is string error) EditorGUILayout.LabelField(error, EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawNode(PlayerActionSet.NodeLayout node)
        {
            PlayerGraphSidebarGUI.DrawHeaderBanner(PlayerActionGraphView.NodeTitle(node), PlayerGraphSidebarGUI.NodeHeaderColor(node));
            if (node.kind == ActionSourceKind.Action)
            {
                using (new PlayerGraphSidebarGUI.SectionScope("Action"))
                {
                    EditorGUI.BeginChangeCheck();
                    ActionAsset action;
                    using (new PlayerGraphSidebarGUI.LabelWidthScope(60))
                        action = (ActionAsset)EditorGUILayout.ObjectField("Action", node.action, typeof(ActionAsset), false);
                    if (EditorGUI.EndChangeCheck()) { _doc.AssignAction(node.id, action); QueueRefresh(); return; }
                }
            }
            using (new PlayerGraphSidebarGUI.SectionScope("Bindings"))
            {
                if (node.kind == ActionSourceKind.Action)
                {
                    _incomingBindings ??= CreateBindingList(node, incoming: true);
                    _incomingBindings.DoLayoutList();
                    EditorGUILayout.Space(8);
                }
                _outgoingBindings ??= CreateBindingList(node, incoming: false);
                _outgoingBindings.DoLayoutList();
            }
        }

        private ReorderableList CreateBindingList(PlayerActionSet.NodeLayout node, bool incoming)
        {
            var links = _doc.Links.Where(l => (incoming ? l.target : l.source) == node).ToList();
            return PlayerGraphSidebarGUI.CreateBindingList(links, incoming,
                id => _graph.SelectBinding(id, revealIfOutsideView: true));
        }
    }
}
