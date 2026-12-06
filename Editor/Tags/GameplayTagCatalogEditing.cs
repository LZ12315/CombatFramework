using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CombatSample.Tags.Editor
{
    // Edits validate before changing the draft. Production data changes only on Save.
    internal static class GameplayTagCatalogEditing
    {
        internal const string AssetPath = "Assets/Resources/Tags/GameplayTagCatalog.asset";

        internal static GameplayTagCatalog[] Sources() => Resources.LoadAll<GameplayTagCatalog>(GameplayTagCatalog.ResourceFolder)
            .OrderBy(asset => AssetDatabase.GetAssetPath(asset), StringComparer.Ordinal).ToArray();

        internal static GameplayTagCatalog[] OtherSources(GameplayTagCatalog source) => Sources().Where(asset => asset != source).ToArray();

        internal static Dictionary<int, string[]> SharedCatalogNames(TagCatalog catalog, IEnumerable<GameplayTagCatalog> others)
        {
            var result = new Dictionary<int, string[]>();
            if (catalog == null || others == null) return result;

            var namesById = new Dictionary<int, SortedSet<string>>();
            foreach (GameplayTagCatalog asset in others)
            {
                if (asset == null) continue;
                TagCatalog otherCatalog;
                try { otherCatalog = asset.Build(); }
                catch (Exception) { continue; } // Unrelated broken assets must not interrupt UI drawing.

                foreach (Tag tag in catalog.Tags)
                {
                    if (!otherCatalog.Tags.Any(otherTag => otherTag.Id == tag.Id || IsInBranch(otherTag.FullTagName, tag.FullTagName)))
                        continue;
                    if (!namesById.TryGetValue(tag.Id, out var names))
                    {
                        names = new SortedSet<string>(StringComparer.Ordinal);
                        namesById.Add(tag.Id, names);
                    }
                    names.Add(asset.name);
                }
            }

            foreach (var pair in namesById) result.Add(pair.Key, pair.Value.ToArray());
            return result;
        }

        internal static void ValidateCombined(GameplayTagCatalog draft, IEnumerable<GameplayTagCatalog> others) =>
            GameplayTagCatalog.BuildCombined(others.Concat(new[] { draft }));

        [Serializable]
        private sealed class State
        {
            public int formatVersion;
            public TagCatalog.Entry[] entries;
            public int[] retiredIds;
        }

        internal static string Snapshot(GameplayTagCatalog asset)
        {
            using (var data = new SerializedObject(asset))
            {
                var entries = data.FindProperty("entries");
                var retired = data.FindProperty("retiredIds");
                var state = new State {
                    formatVersion = data.FindProperty("formatVersion").intValue,
                    entries = new TagCatalog.Entry[entries.arraySize], retiredIds = new int[retired.arraySize]
                };
                for (int i = 0; i < entries.arraySize; i++)
                {
                    var entry = entries.GetArrayElementAtIndex(i);
                    state.entries[i] = new TagCatalog.Entry(entry.FindPropertyRelative("id").intValue, entry.FindPropertyRelative("path").stringValue);
                }
                for (int i = 0; i < retired.arraySize; i++) state.retiredIds[i] = retired.GetArrayElementAtIndex(i).intValue;
                return JsonUtility.ToJson(state);
            }
        }

        internal static GameplayTagCatalog CreateDraft(GameplayTagCatalog source)
        {
            var draft = ScriptableObject.CreateInstance<GameplayTagCatalog>();
            draft.hideFlags = HideFlags.HideAndDontSave;
            JsonUtility.FromJsonOverwrite(Snapshot(source), draft);
            return draft;
        }

        internal static void Commit(GameplayTagCatalog draft, GameplayTagCatalog source, string baseline,
            IEnumerable<GameplayTagCatalog> others = null)
        {
            _ = draft.Build();
            if (others != null) ValidateCombined(draft, others);
            if (Snapshot(source) != baseline)
                throw new InvalidOperationException("The source catalog was modified externally. Copy any needed names, then discard this draft and reload.");
            // Save is not a second edit in the Undo stack. Undo continues to target the
            // draft, so undoing after Save cannot silently desynchronize the live registry.
            JsonUtility.FromJsonOverwrite(Snapshot(draft), source);
            EditorUtility.SetDirty(source);
            AssetDatabase.SaveAssetIfDirty(source);
        }

        internal static List<TagCatalog.Entry> Read(GameplayTagCatalog asset) => asset.Build().Tags
            .Select(tag => new TagCatalog.Entry(tag.Id, tag.FullTagName)).ToList();

        internal static int Add(GameplayTagCatalog draft, string path, IEnumerable<GameplayTagCatalog> others = null)
        {
            ValidatePath(path);
            var entries = Read(draft);
            if (entries.Any(entry => entry.path == path)) throw new ArgumentException("Tag already exists: " + path);
            var used = new HashSet<int>(entries.Select(entry => entry.id));
            var otherFiles = (others ?? Enumerable.Empty<GameplayTagCatalog>()).ToArray();
            var combined = GameplayTagCatalog.BuildCombined(otherFiles.Concat(new[] { draft }));
            if (combined.Find(path) != null) throw new ArgumentException("Tag already exists in another catalog: " + path);
            used.UnionWith(combined.Tags.Select(tag => tag.Id));
            foreach (var file in otherFiles) used.UnionWith(file.RetiredIds);
            using (var data = new SerializedObject(draft))
            {
                var retired = data.FindProperty("retiredIds");
                for (int i = 0; i < retired.arraySize; i++) used.Add(retired.GetArrayElementAtIndex(i).intValue);
            }
            var paths = new HashSet<string>(entries.Select(entry => entry.path), StringComparer.Ordinal);
            string current = "";
            int selected = 0;
            foreach (string segment in path.Split('.'))
            {
                current = current.Length == 0 ? segment : current + "." + segment;
                if (!paths.Add(current)) continue;
                int id = combined.Find(current)?.Id ?? 0;
                if (id == 0)
                    do { id = BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0); } while (id == 0 || !used.Add(id));
                entries.Add(new TagCatalog.Entry(id, current));
                selected = id;
            }
            Apply(draft, entries, Array.Empty<int>(), "Add Tag");
            return selected;
        }

        internal static void Rename(GameplayTagCatalog draft, int id, string name, IEnumerable<GameplayTagCatalog> others = null)
        {
            ValidatePath(name);
            if (name.Contains(".")) throw new ArgumentException("Enter only the current segment name without dots.");
            var tag = draft.Build().Find(id) ?? throw new ArgumentException("The selected tag no longer exists.");
            string path = tag.ParentTag == null ? name : tag.ParentTag.FullTagName + "." + name;
            if (path == tag.FullTagName) return;
            var otherFiles = others?.ToArray();
            if (otherFiles != null && GameplayTagCatalog.BuildCombined(otherFiles).Tags.Any(item => IsInBranch(item.FullTagName, tag.FullTagName)))
                throw new InvalidOperationException("This branch is shared with another catalog and cannot be renamed here alone.");
            var entries = Read(draft);
            if (entries.Any(entry => entry.path == path)) throw new ArgumentException("A sibling tag with that name already exists: " + name);
            foreach (var entry in entries)
                if (IsInBranch(entry.path, tag.FullTagName)) entry.path = path + entry.path.Substring(tag.FullTagName.Length);
            ValidateProposed(draft, entries, Array.Empty<int>(), otherFiles);
            Apply(draft, entries, Array.Empty<int>(), "Rename Tag");
        }

        internal static int Remove(GameplayTagCatalog draft, int id, IEnumerable<GameplayTagCatalog> others = null)
        {
            var tag = draft.Build().Find(id) ?? throw new ArgumentException("The selected tag no longer exists.");
            var entries = Read(draft);
            var otherFiles = (others ?? Enumerable.Empty<GameplayTagCatalog>()).ToArray();
            var elsewhere = new HashSet<int>(GameplayTagCatalog.BuildCombined(otherFiles).Tags.Select(item => item.Id));
            var retired = entries.Where(entry => IsInBranch(entry.path, tag.FullTagName) && !elsewhere.Contains(entry.id)).Select(entry => entry.id).ToArray();
            entries.RemoveAll(entry => IsInBranch(entry.path, tag.FullTagName));
            ValidateProposed(draft, entries, retired, otherFiles);
            Apply(draft, entries, retired, "Delete Tag Branch");
            return tag.ParentTag?.Id ?? 0;
        }

        internal static bool IsInBranch(string path, string parent) => path == parent || path.StartsWith(parent + ".", StringComparison.Ordinal);

        private static void ValidateProposed(GameplayTagCatalog draft, List<TagCatalog.Entry> entries, int[] retired,
            IEnumerable<GameplayTagCatalog> others)
        {
            if (others == null) return;
            var proposed = ScriptableObject.CreateInstance<GameplayTagCatalog>();
            try
            {
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new State { formatVersion = 1,
                    entries = entries.ToArray(), retiredIds = draft.RetiredIds.Concat(retired).ToArray() }), proposed);
                ValidateCombined(proposed, others);
            }
            finally { UnityEngine.Object.DestroyImmediate(proposed); }
        }

        internal static HashSet<int> Filter(TagCatalog catalog, string search)
        {
            var visible = new HashSet<int>();
            foreach (Tag tag in catalog.Tags)
                if (string.IsNullOrWhiteSpace(search) || tag.FullTagName.IndexOf(search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                    for (Tag node = tag; node != null; node = node.ParentTag) visible.Add(node.Id);
            return visible;
        }

        private static void ValidatePath(string path)
        {
            if (!TagCatalog.IsValidPath(path) || path.Any(char.IsControl))
                throw new ArgumentException("Tag names cannot be empty; dot-separated segments cannot be empty, padded with spaces, or contain control characters.");
        }

        private static void Apply(GameplayTagCatalog draft, List<TagCatalog.Entry> entries, int[] retiredIds, string undoName)
        {
            _ = new TagCatalog(entries);
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(undoName);
            using (var data = new SerializedObject(draft))
            {
                var values = data.FindProperty("entries");
                var sorted = entries.OrderBy(entry => entry.path, StringComparer.Ordinal).ToArray();
                values.arraySize = sorted.Length;
                for (int i = 0; i < sorted.Length; i++)
                {
                    var value = values.GetArrayElementAtIndex(i);
                    value.FindPropertyRelative("id").intValue = sorted[i].id;
                    value.FindPropertyRelative("path").stringValue = sorted[i].path;
                }
                var retired = data.FindProperty("retiredIds");
                foreach (int id in retiredIds)
                {
                    int index = retired.arraySize++;
                    retired.GetArrayElementAtIndex(index).intValue = id;
                }
                data.ApplyModifiedProperties();
            }
        }
    }
}
