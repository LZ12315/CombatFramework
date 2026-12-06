using System;
using System.Collections.Generic;
using UnityEngine;

namespace CombatSample.Tags
{
    [CreateAssetMenu(fileName = "GameplayTagCatalog", menuName = "CombatSample/Tags/Gameplay Tag Catalog", order = 130)]
    public sealed class GameplayTagCatalog : ScriptableObject
    {
        public const string ResourcePath = "Tags/GameplayTagCatalog";
        public const string ResourceFolder = "Tags";
        [SerializeField, HideInInspector] private int formatVersion = 1;
        [SerializeField] private TagCatalog.Entry[] entries = Array.Empty<TagCatalog.Entry>();
        // Deleted identities remain reserved and must never be reassigned to another meaning.
        [SerializeField, HideInInspector] private int[] retiredIds = Array.Empty<int>();
        public IReadOnlyList<int> RetiredIds => Array.AsReadOnly(retiredIds);

        public TagCatalog Build()
        {
            if (formatVersion != 1) throw new InvalidOperationException("Unsupported gameplay tag catalog version: " + formatVersion);
            var catalog = new TagCatalog(entries);
            foreach (int id in retiredIds)
                if (catalog.Find(id) != null) throw new InvalidOperationException("A retired tag ID was reused: " + id);
            return catalog;
        }

        public static void ConfigureLoader() => TagRegistry.ConfigureLoader(Load);

        /// <summary>Each file is self-contained; shared ancestors must have exactly the same persisted identity.</summary>
        public static TagCatalog BuildCombined(IEnumerable<GameplayTagCatalog> assets)
        {
            if (assets == null) throw new ArgumentNullException(nameof(assets));
            var byId = new Dictionary<int, TagCatalog.Entry>();
            var byPath = new Dictionary<string, TagCatalog.Entry>(StringComparer.Ordinal);
            var retired = new HashSet<int>();
            foreach (var asset in assets)
            {
                if (asset == null) throw new ArgumentException("A tag catalog is missing.");
                TagCatalog catalog;
                try { catalog = asset.Build(); }
                catch (Exception error) { throw new InvalidOperationException("Invalid tag catalog '" + asset.name + "': " + error.Message, error); }
                retired.UnionWith(asset.retiredIds);
                foreach (Tag tag in catalog.Tags)
                {
                    if (byId.TryGetValue(tag.Id, out var sameId) && sameId.path != tag.FullTagName)
                        throw new InvalidOperationException($"Catalog '{asset.name}' maps ID {tag.Id} to both '{sameId.path}' and '{tag.FullTagName}'.");
                    if (byPath.TryGetValue(tag.FullTagName, out var samePath) && samePath.id != tag.Id)
                        throw new InvalidOperationException($"Catalog '{asset.name}' assigns conflicting IDs ({samePath.id} / {tag.Id}) to '{tag.FullTagName}'.");
                    var entry = new TagCatalog.Entry(tag.Id, tag.FullTagName);
                    byId[tag.Id] = entry;
                    byPath[tag.FullTagName] = entry;
                }
            }
            foreach (int id in retired)
                if (byId.ContainsKey(id)) throw new InvalidOperationException("Retired tag ID reused across catalogs: " + id);
            return new TagCatalog(byId.Values);
        }

        private static TagCatalog Load()
        {
            var assets = Resources.LoadAll<GameplayTagCatalog>(ResourceFolder);
            if (assets.Length == 0) throw new InvalidOperationException("Missing gameplay tag catalogs in Resources/" + ResourceFolder);
            return BuildCombined(assets);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntime() => ConfigureLoader();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void LoadBeforeActors() { _ = TagRegistry.Current; }
    }
}
