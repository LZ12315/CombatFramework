#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace CombatSample.ActionAuthoring
{
    internal sealed class PlayerActionGraphView : GraphView
    {
        private readonly Action<string> _selected;
        private readonly Action _changed;
        private PlayerActionGraphDocument _doc;
        private bool _rebuilding;
        private List<string> _pastedSelection;

        private sealed class Endpoint
        {
            public string nodeId;
        }

        // This port selects an existing binding. Its label and connector are one click target.
        private sealed class BindingRowPort : Port
        {
            internal BindingRowPort(Direction direction)
                : base(Orientation.Horizontal, direction, Capacity.Single, typeof(ActionAsset)) { }

            public override bool ContainsPoint(Vector2 localPoint) => new Rect(Vector2.zero, layout.size).Contains(localPoint);
        }

        internal PlayerActionGraphView(Action<string> selected, Action changed)
        {
            _selected = selected;
            _changed = changed;
            style.flexGrow = 1;
            SetupZoom(ContentZoomer.DefaultMinScale, ContentZoomer.DefaultMaxScale);
            this.AddManipulator(new ContentDragger());
            this.AddManipulator(new SelectionDragger());
            this.AddManipulator(new RectangleSelector());
            var grid = new GridBackground();
            Insert(0, grid);
            grid.StretchToParentSize();
            graphViewChanged = OnGraphChanged;
            serializeGraphElements = CopyElements;
            canPasteSerializedData = PlayerActionGraphClipboard.CanPaste;
            unserializeAndPaste = (_, text) => Paste(text);
            RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
            RegisterCallback<DragPerformEvent>(OnDragPerform);
        }

        internal void Load(PlayerActionGraphDocument doc, string selectedToken)
        {
            var selectedTokens = selection.OfType<GraphElement>().Select(element => element.userData as string).ToList();
            if (_doc != doc || !selectedTokens.Contains(selectedToken))
                selectedTokens = new List<string> { selectedToken };
            if (_doc == doc && _pastedSelection != null) selectedTokens = _pastedSelection;
            _pastedSelection = null;
            _rebuilding = true;
            try
            {
                ClearSelection();
                foreach (Edge edge in edges.ToList())
                {
                    edge.output?.Disconnect(edge);
                    edge.input?.Disconnect(edge);
                }
                foreach (GraphElement element in graphElements.ToList()) RemoveElement(element);
                _doc = doc;
                if (doc == null || doc.Error != null) return;
                var views = new Dictionary<string, Node>();
                foreach (var data in doc.Nodes)
                {
                    var node = new Node { title = NodeTitle(data), userData = "n:" + data.id, viewDataKey = data.id };
                    node.titleContainer.style.backgroundColor = NodeTitleColor(data);
                    if (data.kind != ActionSourceKind.Action) node.capabilities &= ~Capabilities.Deletable;
                    node.capabilities |= Capabilities.Copiable;
                    node.SetPosition(new Rect(data.position, new Vector2(250f, 100f)));
                    node.style.minWidth = 250f;
                    if (data.kind == ActionSourceKind.Action)
                    {
                        Port input = MakePort(data.id, Direction.Input, "Target");
                        node.inputContainer.Add(input);
                    }
                    Port output = MakePort(data.id, Direction.Output, "Bindings");
                    node.outputContainer.Add(output);
                    node.RegisterCallback<MouseDownEvent>(evt =>
                    {
                        if (evt.button == 0 && evt.clickCount == 2 && data.action != null)
                        {
                            ActionAssetOpenHandler.Open(data.action);
                            evt.StopPropagation();
                        }
                    });
                    views.Add(data.id, node);
                    AddElement(node);
                }
                foreach (var link in doc.Links)
                {
                    var binding = link.binding;
                    Node source = views[link.source.id], target = views[link.target.id];
                    // One compact row per binding; never enumerate the complete condition set here.
                    string caption = Summary(binding);
                    string shortCaption = caption;
                    if (shortCaption.Length > 30) shortCaption = shortCaption.Substring(0, 29) + "…";
                    Port output = MakeBindingPort(binding.Id, Direction.Output, shortCaption, caption);
                    Port input = MakeBindingPort(binding.Id, Direction.Input, shortCaption, caption);
                    source.outputContainer.Add(output);
                    target.inputContainer.Add(input);
                    var edge = new Edge
                    {
                        // Add the edge behind nodes immediately. Moving layers after selection
                        // temporarily detaches the edge and GraphView clears its selection.
                        layer = -1,
                        output = output, input = input, userData = "b:" + binding.Id,
                        viewDataKey = binding.Id, tooltip = caption,
                    };
                    edge.capabilities |= Capabilities.Copiable | Capabilities.Deletable;
                    // Existing edges select only; dragging a creation port creates a NEW binding.
                    // Don't let GraphView's reconnect gesture delete a condition-bearing binding.
                    edge.RegisterCallback<MouseDownEvent>(evt =>
                    {
                        if (evt.button != 0) return;
                        Focus();
                        bool additive = evt.actionKey || evt.shiftKey;
                        if (!additive) ClearSelection();
                        if (additive && selection.Contains(edge)) RemoveFromSelection(edge);
                        else AddToSelection(edge);
                        evt.StopImmediatePropagation();
                    }, TrickleDown.TrickleDown);
                    output.Connect(edge);
                    input.Connect(edge);
                    AddElement(edge);
                }
                foreach (Node node in views.Values)
                {
                    node.RefreshExpandedState();
                    node.RefreshPorts();
                }
                foreach (GraphElement element in graphElements.ToList())
                    if (element.userData is string token && selectedTokens.Contains(token)) AddToSelection(element);
            }
            finally { _rebuilding = false; }
        }

        private static Port MakePort(string nodeId, Direction direction, string caption)
        {
            Port port = Port.Create<Edge>(Orientation.Horizontal, direction, Port.Capacity.Multi, typeof(ActionAsset));
            port.portName = caption;
            port.userData = new Endpoint { nodeId = nodeId };
            return port;
        }

        private Port MakeBindingPort(string bindingId, Direction direction, string caption, string tooltip)
        {
            var port = new BindingRowPort(direction);
            port.portName = caption;
            port.tooltip = tooltip;
            // These are selection rows, not connection-creation ports. Intercept before EdgeConnector.
            port.RegisterCallback<MouseDownEvent>(evt =>
            {
                if (evt.button != 0) return;
                SelectBinding(bindingId);
                evt.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            return port;
        }

        public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter nodeAdapter)
        {
            if (startPort.userData is not Endpoint) return new List<Port>();
            return ports.ToList().Where(port => port != startPort && port.direction != startPort.direction
                && port.userData is Endpoint).ToList();
        }

        internal void SelectBinding(string bindingId, bool revealIfOutsideView = false)
        {
            string token = "b:" + bindingId;
            Edge edge = edges.ToList().Find(e => e.userData as string == token);
            if (edge == null) return;
            ClearSelection();
            AddToSelection(edge);
            Focus();
            if (!revealIfOutsideView) return;
            Rect viewport = this.ChangeCoordinatesTo(edge, contentRect);
            if (edge.Overlaps(viewport)) return;
            // Endpoints are available even before the edge's first painted polyline.
            Vector2 from = edge.edgeControl.from;
            Vector2 to = edge.edgeControl.to;
            if (viewport.Contains(from) || viewport.Contains(to)) return;

            Vector2 midpoint = edge.ChangeCoordinatesTo(this, (from + to) * 0.5f);
            Vector2 offset = contentRect.center - midpoint;
            UpdateViewTransform(viewTransform.position + (Vector3)offset, viewTransform.scale);
        }

        private GraphViewChange OnGraphChanged(GraphViewChange change)
        {
            if (_rebuilding || _doc == null) return change;
            if (change.edgesToCreate != null)
            {
                foreach (Edge edge in change.edgesToCreate)
                    if (edge.output?.userData is Endpoint source && edge.input?.userData is Endpoint target)
                    {
                        var binding = _doc.Connect(source.nodeId, target.nodeId);
                        _selected("b:" + binding.Id);
                    }
                change.edgesToCreate.Clear();
                _changed();
            }
            if (change.elementsToRemove != null)
            {
                Tokens(change.elementsToRemove, out var nodes, out var bindings);
                _doc.Remove(nodes, bindings);
                _changed();
            }
            if (change.movedElements != null)
            {
                var positions = new Dictionary<string, Vector2>();
                foreach (Node node in change.movedElements.OfType<Node>())
                    if (node.userData is string token && token.StartsWith("n:", StringComparison.Ordinal))
                        positions[token.Substring(2)] = node.GetPosition().position;
                _doc.MoveNodes(positions);
                _changed();
            }
            return change;
        }

        // GraphView's defaults only enable Copy/Cut for nodes and groups, not edges.
        protected override bool canCopySelection => selection.OfType<GraphElement>().Any(element => element.IsCopiable());
        protected override bool canCutSelection => canCopySelection;

        private string CopyElements(IEnumerable<GraphElement> elements)
        {
            if (_doc == null) return string.Empty;
            Tokens(elements, out var nodes, out var bindings);
            return PlayerActionGraphClipboard.Copy(_doc, nodes, bindings);
        }

        private void Paste(string text)
        {
            if (_doc == null || !PlayerActionGraphClipboard.Paste(_doc, text, new Vector2(45f, 45f), out _pastedSelection)) return;
            if (_pastedSelection.Count > 0) _selected(_pastedSelection[_pastedSelection.Count - 1]);
            _changed();
        }

        private static void Tokens(IEnumerable<GraphElement> elements, out List<string> nodes, out List<string> bindings)
        {
            nodes = new List<string>();
            bindings = new List<string>();
            foreach (GraphElement element in elements)
            {
                if (element.userData is not string token || token.Length < 3) continue;
                if (token.StartsWith("n:", StringComparison.Ordinal)) nodes.Add(token.Substring(2));
                else if (token.StartsWith("b:", StringComparison.Ordinal)) bindings.Add(token.Substring(2));
            }
        }

        public override void AddToSelection(ISelectable selectable)
        {
            base.AddToSelection(selectable);
            if (selectable is Edge edge) edge.BringToFront();
            NotifySelection();
        }

        public override void RemoveFromSelection(ISelectable selectable)
        {
            base.RemoveFromSelection(selectable);
            NotifySelection();
        }

        public override void ClearSelection()
        {
            base.ClearSelection();
            NotifySelection();
        }

        private void NotifySelection()
        {
            if (!_rebuilding) _selected((selection.LastOrDefault() as GraphElement)?.userData as string);
        }

        public override void BuildContextualMenu(ContextualMenuPopulateEvent evt)
        {
            base.BuildContextualMenu(evt);
            if (_doc == null || _doc.Error != null) return;
            if (evt.target is Edge edge && edge.userData is string token)
            {
                string id = token.Substring(2);
                int index = _doc.Set.EditorBindings.FindIndex(b => b.Id == id);
                evt.menu.AppendAction("Request Order/Move Earlier", _ => { _doc.MoveBinding(id, -1); _changed(); },
                    index > 0 ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
                evt.menu.AppendAction("Request Order/Move Later", _ => { _doc.MoveBinding(id, 1); _changed(); },
                    index < _doc.Set.Bindings.Count - 1 ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
                evt.menu.AppendAction("Copy Binding", _ => CopySelectionCallback(),
                    _ => canCopySelection ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
                evt.menu.AppendAction("Cut Binding", _ => CutSelectionCallback(),
                    _ => canCutSelection ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
                evt.menu.AppendAction("Duplicate Binding", _ => DuplicateSelectionCallback(),
                    _ => canDuplicateSelection ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            }
            Vector2 position = contentViewContainer.WorldToLocal(evt.mousePosition);
            evt.menu.AppendSeparator();
            evt.menu.AppendAction("Add Action", _ =>
            {
                var node = _doc.AddNode(ActionSourceKind.Action, null, position);
                _selected("n:" + node.id);
                _changed();
            });
        }

        private void OnDragUpdated(DragUpdatedEvent evt)
        {
            if (_doc == null || _doc.Error != null || !DragAndDrop.objectReferences.OfType<ActionAsset>().Any()) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            evt.StopPropagation();
        }

        private void OnDragPerform(DragPerformEvent evt)
        {
            if (_doc == null || _doc.Error != null) return;
            var actions = DragAndDrop.objectReferences.OfType<ActionAsset>().ToArray();
            if (actions.Length == 0) return;
            DragAndDrop.AcceptDrag();
            Vector2 position = contentViewContainer.WorldToLocal(evt.mousePosition);
            foreach (ActionAsset action in actions)
            {
                var node = _doc.AddNode(ActionSourceKind.Action, action, position);
                _selected("n:" + node.id);
                position += new Vector2(35f, 80f);
            }
            _changed();
            evt.StopPropagation();
        }

        // Role-based node title colors inspired by Unity Animator's Entry / Any State / State distinction:
        // https://docs.unity3d.com/cn/2022.3/Manual/AnimatorWindow.html
        private static Color NodeTitleColor(PlayerActionSet.NodeLayout node)
        {
            bool pro = EditorGUIUtility.isProSkin;
            if (node.kind == ActionSourceKind.Neutral)
                return pro ? new Color(46f / 255f, 92f / 255f, 78f / 255f, 0.92f) : new Color(154f / 255f, 198f / 255f, 184f / 255f, 0.95f);
            if (node.kind == ActionSourceKind.Any)
                return pro ? new Color(112f / 255f, 84f / 255f, 46f / 255f, 0.92f) : new Color(214f / 255f, 188f / 255f, 146f / 255f, 0.95f);
            if (node.action == null)
                return pro ? new Color(108f / 255f, 52f / 255f, 54f / 255f, 0.92f) : new Color(214f / 255f, 162f / 255f, 164f / 255f, 0.95f);
            if (node.action is ActionSequence)
                return pro ? new Color(78f / 255f, 62f / 255f, 102f / 255f, 0.92f) : new Color(184f / 255f, 170f / 255f, 210f / 255f, 0.95f);
            return pro ? new Color(52f / 255f, 74f / 255f, 98f / 255f, 0.92f) : new Color(164f / 255f, 188f / 255f, 214f / 255f, 0.95f);
        }

        internal static string NodeTitle(PlayerActionSet.NodeLayout node, string unassigned = "Unassigned Action")
        {
            if (node.kind != ActionSourceKind.Action) return node.kind.ToString();
            return node.action != null ? node.action.name : unassigned;
        }

        internal static string Summary(PlayerActionBinding b)
        {
            var parts = new List<string>();
            if (b.input?.clips is { Length: > 0 } steps)
                parts.Add(string.Join(" → ", steps.Select(s => s.type == InputEventType.DirectionEntered ? "Enter " + s.direction :
                    ObjectNames.NicifyVariableName(s.button.ToString()) + (s.type == InputEventType.ButtonReleased ? " Released" : " Pressed"))));
            if (b.input?.states != null)
                parts.AddRange(b.input.states.Select(s => s.type == InputStateType.Direction ? "Current " + s.direction :
                    ObjectNames.NicifyVariableName(s.button.ToString()) + (s.held ? " Held" : " Not Held")));
            if (b.conditions?.Count > 0) parts.Add($"{b.conditions.Count} condition{(b.conditions.Count == 1 ? "" : "s")}");
            return parts.Count > 0 ? string.Join(" + ", parts) : "Unconfigured";
        }
    }
}
#endif
