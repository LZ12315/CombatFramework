using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Node = PlayerActionSet.NodeLayout;

// A view of one PlayerActionSet, not another serialized graph. Opening an old/list-authored set
// projects its endpoints without dirtying it. The first topology edit persists their identities.
internal sealed class PlayerActionGraphDocument
{
    internal sealed class Link
    {
        public readonly PlayerActionBinding binding;
        public readonly Node source, target;
        public Link(PlayerActionBinding binding, Node source, Node target)
        { this.binding = binding; this.source = source; this.target = target; }
    }

    internal readonly PlayerActionSet Set;
    internal readonly List<Node> Nodes = new();
    internal readonly List<Link> Links = new();
    internal string Error { get; private set; }
    internal PlayerActionGraphDocument(PlayerActionSet set) { Set = set; Refresh(); }
    internal Node FindNode(string id) => Nodes.Find(n => n.id == id);
    internal Link FindLink(string id) => Links.Find(l => l.binding.Id == id);
    internal static string NewId() => Guid.NewGuid().ToString("N");

    internal void Refresh()
    {
        Nodes.Clear(); Links.Clear(); Error = null;
        if (Set == null) return;
        var ids = new HashSet<string>();
        foreach (var b in Set.Bindings)
            if (b == null || string.IsNullOrEmpty(b.Id) || !ids.Add(b.Id))
            { Error = "Missing or duplicate binding ID; cannot safely identify this set's connections."; return; }
        for (int i = 0; i < Set.EditorLayout.Count; i++)
        {
            var n = Set.EditorLayout[i];
            if (n == null) continue;
            string id = string.IsNullOrEmpty(n.id) ? "layout:" + i : n.id;
            if (FindNode(id) != null) { Error = "Duplicate graph node ID."; return; }
            Nodes.Add(new Node { id = id, kind = n.kind, action = n.action, position = n.position });
        }
        Resolve(null, ActionSourceKind.Neutral, null, "neutral");
        Resolve(null, ActionSourceKind.Any, null, "any");
        foreach (var b in Set.Bindings)
        {
            var source = Resolve(b.sourceNodeId, b.sourceKind, b.sourceAction, "src:" + b.Id);
            var target = Resolve(b.targetNodeId, ActionSourceKind.Action, b.targetAction, "dst:" + b.Id);
            Links.Add(new Link(b, source, target));
        }
    }

    private Node Resolve(string endpoint, ActionSourceKind kind, ActionAsset action, string fallbackId)
    {
        var n = FindNode(endpoint);
        if (n != null && n.kind == kind && (kind != ActionSourceKind.Action || n.action == action)) return n;
        // Never coalesce two unknown Actions merely because their Unity references are both null.
        if (kind != ActionSourceKind.Action || action != null)
        {
            n = Nodes.Find(x => x.kind == kind && (kind != ActionSourceKind.Action || x.action == action));
            if (n != null) return n;
        }
        int i = Nodes.Count(x => x.kind == ActionSourceKind.Action);
        n = new Node { kind = kind, action = kind == ActionSourceKind.Action ? action : null,
            id = FindNode(fallbackId) == null ? fallbackId : NewId(), position = kind == ActionSourceKind.Action
                ? new Vector2(480 + 440 * (i / 3), 40 + 250 * (i % 3)) : new Vector2(30, kind == ActionSourceKind.Any ? 300 : 40) };
        Nodes.Add(n);
        return n;
    }

    internal void Save()
    {
        if (Error != null) return;
        // Explicit Save also captures inferred endpoints of pre-graph sets. Opening alone never writes them.
        if (Nodes.Count != Set.EditorLayout.Count || Set.EditorLayout.Any(n => n == null || string.IsNullOrEmpty(n.id)) ||
            Links.Any(l => l.binding.sourceNodeId != l.source.id || l.binding.targetNodeId != l.target.id))
        {
            Undo.RegisterCompleteObjectUndo(Set, "Save Player Graph Layout");
            WriteLayout(); EditorUtility.SetDirty(Set);
        }
        AssetDatabase.SaveAssetIfDirty(Set);
    }

    internal void WriteLayout()
    {
        Set.EditorLayout.Clear(); Set.EditorLayout.AddRange(Nodes);
        foreach (var l in Links)
        { l.binding.sourceNodeId = l.source.id; l.binding.targetNodeId = l.target.id; }
    }

    internal void Change(string label, Action edit)
    {
        if (Error != null) throw new InvalidOperationException(Error);
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.RegisterCompleteObjectUndo(Set, label);
        try
        {
            WriteLayout(); edit(); EditorUtility.SetDirty(Set); Undo.CollapseUndoOperations(group);
        }
        catch { Undo.RevertAllDownToGroup(group); throw; }
        finally { Refresh(); }
    }

    internal Node AddNode(ActionSourceKind kind, ActionAsset action, Vector2 position)
    {
        var existing = Nodes.Find(n => n.kind == kind && (kind != ActionSourceKind.Action || (action != null && n.action == action)));
        if (existing != null) return existing;
        var node = new Node { id = NewId(), kind = kind, action = action, position = position };
        Change("Add Action Node", () => Set.EditorLayout.Add(node));
        return FindNode(node.id);
    }

    internal PlayerActionBinding Connect(string sourceId, string targetId)
    {
        var source = FindNode(sourceId); var target = FindNode(targetId);
        if (source == null || target == null || target.kind != ActionSourceKind.Action)
            throw new ArgumentException("Connect a source to an Action target.");
        var b = new PlayerActionBinding { sourceNodeId = source.id, targetNodeId = target.id,
            sourceKind = source.kind, sourceAction = source.action, targetAction = target.action };
        Change("Add Player Binding", () => Set.EditorBindings.Add(b));
        return b;
    }

    internal void AssignAction(string nodeId, ActionAsset action)
    {
        var node = FindNode(nodeId);
        if (node == null || node.kind != ActionSourceKind.Action || node.action == action) return;
        Change("Assign Graph Action", () =>
        {
            node.action = action;
            foreach (var l in Links)
            {
                if (l.source == node) l.binding.sourceAction = action;
                if (l.target == node) l.binding.targetAction = action;
            }
        });
    }

    internal void MoveNodes(IReadOnlyDictionary<string, Vector2> positions)
    {
        var changed = Nodes.Where(n => positions.TryGetValue(n.id, out var p) && n.position != p).ToList();
        if (changed.Count != 0) Change("Move Graph Nodes", () => { foreach (var n in changed) n.position = positions[n.id]; });
    }

    internal void MoveBinding(string id, int delta)
    {
        int from = Set.EditorBindings.FindIndex(b => b.Id == id), to = from + delta;
        if (from < 0 || to < 0 || to >= Set.Bindings.Count || to == from) return;
        Change("Reorder Player Binding", () =>
        { var b = Set.EditorBindings[from]; Set.EditorBindings.RemoveAt(from); Set.EditorBindings.Insert(to, b); });
    }

    internal void Remove(IEnumerable<string> nodeIds, IEnumerable<string> bindingIds)
    {
        var nodes = new HashSet<string>(nodeIds); var bindings = new HashSet<string>(bindingIds);
        nodes.RemoveWhere(id => FindNode(id)?.kind != ActionSourceKind.Action);
        if (nodes.Count == 0 && bindings.Count == 0) return;
        Change("Delete Graph Selection", () =>
        {
            Set.EditorBindings.RemoveAll(b => bindings.Contains(b.Id) || nodes.Contains(b.sourceNodeId) || nodes.Contains(b.targetNodeId));
            Set.EditorLayout.RemoveAll(n => nodes.Contains(n.id));
        });
    }
}
