using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Node = PlayerActionSet.NodeLayout;

internal static class PlayerActionGraphClipboard
{
    // JsonUtility keeps Unity object references by instance ID, so never accept another session's clipboard.
    private const string Key = "CombatSample.PlayerActionGraph.Clipboard";
    private static string Prefix
    {
        get
        {
            string id = SessionState.GetString(Key, "");
            if (id.Length == 0) SessionState.SetString(Key, id = PlayerActionGraphDocument.NewId());
            return Key + "/1/" + id + ":";
        }
    }
    [Serializable] private sealed class SelectionData { public string document; public string[] selectedNodes; }
    internal static bool CanPaste(string text) => text != null && text.StartsWith(Prefix, StringComparison.Ordinal);

    internal static string Copy(PlayerActionGraphDocument graph, IEnumerable<string> nodeIds, IEnumerable<string> bindingIds)
    {
        if (SerializationUtility.HasManagedReferencesWithMissingTypes(graph.Set)) return string.Empty;
        var selected = new HashSet<string>(nodeIds); var edges = new HashSet<string>(bindingIds);
        if (selected.Count == 0 && edges.Count == 0) return string.Empty;
        // One independent serialization host preserves object references and polymorphic condition data.
        var payload = Object.Instantiate(graph.Set);
        try
        {
            new PlayerActionGraphDocument(payload).WriteLayout();
            payload.EditorBindings.RemoveAll(b => !edges.Contains(b.Id) && !(selected.Contains(b.sourceNodeId) && selected.Contains(b.targetNodeId)));
            var needed = new HashSet<string>(selected);
            foreach (var b in payload.Bindings) { needed.Add(b.sourceNodeId); needed.Add(b.targetNodeId); }
            payload.EditorLayout.RemoveAll(n => !needed.Contains(n.id));
            return Prefix + JsonUtility.ToJson(new SelectionData { document = JsonUtility.ToJson(payload), selectedNodes = selected.ToArray() });
        }
        finally { Object.DestroyImmediate(payload); }
    }

    internal static bool Paste(PlayerActionGraphDocument graph, string text, Vector2 offset, out List<string> added)
    {
        added = new List<string>();
        if (!CanPaste(text)) return false;
        var payload = ScriptableObject.CreateInstance<PlayerActionSet>();
        try
        {
            var data = JsonUtility.FromJson<SelectionData>(text.Substring(Prefix.Length));
            if (data?.document == null || data.selectedNodes == null) return false;
            JsonUtility.FromJsonOverwrite(data.document, payload);
            if (SerializationUtility.HasManagedReferencesWithMissingTypes(payload)) return false;
            var selected = new HashSet<string>(data.selectedNodes);
            var map = new Dictionary<string, Node>(); var newNodes = new List<Node>();
            foreach (var n in payload.EditorLayout)
            {
                if (n == null || string.IsNullOrEmpty(n.id) || map.ContainsKey(n.id) || !Enum.IsDefined(typeof(ActionSourceKind), n.kind)) return false;
                var existing = n.kind != ActionSourceKind.Action ? graph.Nodes.Find(x => x.kind == n.kind) :
                    !selected.Contains(n.id) ? graph.FindNode(n.id) : null;
                if (existing != null && existing.kind == n.kind && existing.action == n.action) map.Add(n.id, existing);
                else
                {
                    map.Add(n.id, n); n.id = PlayerActionGraphDocument.NewId(); n.position += offset; newNodes.Add(n);
                }
            }
            foreach (var b in payload.Bindings)
            {
                if (b?.sourceNodeId == null || b.targetNodeId == null || !map.TryGetValue(b.sourceNodeId, out var source)
                    || !map.TryGetValue(b.targetNodeId, out var target) || target.kind != ActionSourceKind.Action) return false;
                b.SetAuthoringId(PlayerActionGraphDocument.NewId());
                b.sourceNodeId = source.id; b.sourceKind = source.kind; b.sourceAction = source.action;
                b.targetNodeId = target.id; b.targetAction = target.action;
            }
            if (newNodes.Count == 0 && payload.Bindings.Count == 0) return false;
            graph.Change("Paste Graph Selection", () =>
            { graph.Set.EditorLayout.AddRange(newNodes); graph.Set.EditorBindings.AddRange(payload.Bindings); });
            added.AddRange(newNodes.Select(n => "n:" + n.id));
            added.AddRange(payload.Bindings.Select(b => "b:" + b.Id));
            return true;
        }
        catch (ArgumentException) { return false; }
        finally { Object.DestroyImmediate(payload); }
    }
}
