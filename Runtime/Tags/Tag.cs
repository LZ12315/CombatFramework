using System;
using System.Collections.Generic;

namespace CombatSample.Tags
{
    /// <summary>A catalog identity. IDs are persisted data, never runtime string hashes.</summary>
    public sealed class Tag
    {
        private readonly List<Tag> _children = new List<Tag>();
        private readonly IReadOnlyList<Tag> _readOnlyChildren;
        public int Id { get; }
        public string FullTagName { get; }
        public string TagName { get; }
        public Tag ParentTag { get; internal set; }
        public IReadOnlyList<Tag> ChildrenTags => _readOnlyChildren;

        internal Tag(int id, string path)
        {
            _readOnlyChildren = _children.AsReadOnly();
            Id = id;
            FullTagName = path;
            TagName = path.Substring(path.LastIndexOf('.') + 1);
        }

        internal void AddChild(Tag child) => _children.Add(child);

        public bool Matches(Tag required)
        {
            if (required == null) return false;
            for (Tag cursor = this; cursor != null; cursor = cursor.ParentTag)
                if (cursor.Id == required.Id) return true;
            return false;
        }

        public bool MatchesExact(Tag other) => other != null && Id == other.Id;
        public bool MatchesAny(TagContainer container) => MatchSet(container, false);
        public bool MatchesAll(TagContainer container) => MatchSet(container, true);
        public bool MatchesAnyExact(TagContainer container)
        {
            if (container == null) throw new ArgumentNullException(nameof(container));
            return container.HasTag(this);
        }

        // A container includes ancestors: an exact whole-set match is this tag's chain.
        public bool MatchesAllExact(TagContainer container)
        {
            if (container == null) throw new ArgumentNullException(nameof(container));
            return container.Tags.Count == 0 || (container.Tags.Count == GetDepth() + 1 && container.HasTag(this));
        }

        private bool MatchSet(TagContainer container, bool all)
        {
            if (container == null) throw new ArgumentNullException(nameof(container));
            foreach (Tag tag in container.Tags)
                if (Matches(tag) != all) return !all;
            return all;
        }

        public int GetDepth()
        {
            int depth = 0;
            for (Tag parent = ParentTag; parent != null; parent = parent.ParentTag) depth++;
            return depth;
        }
        public bool IsLeafTag() => _children.Count == 0;
        public bool IsLeafTagInContainer(TagContainer container) =>
            (container ?? throw new ArgumentNullException(nameof(container))).IsLeafTagInContainer(this);
        public static Tag GetTagFromId(int id) => TagRegistry.Current.Find(id);
        public static Tag GetTagFromFullName(string path) => TagRegistry.Current.Find(path);
        public override string ToString() => FullTagName;
    }

    /// <summary>Validated immutable directory; construction either succeeds entirely or throws.</summary>
    public sealed class TagCatalog
    {
        [Serializable]
        public sealed class Entry
        {
            public int id;
            public string path;
            public Entry() { }
            public Entry(int id, string path) { this.id = id; this.path = path; }
        }

        private readonly Dictionary<int, Tag> _byId = new Dictionary<int, Tag>();
        private readonly Dictionary<string, Tag> _byPath = new Dictionary<string, Tag>(StringComparer.Ordinal);
        private readonly IReadOnlyList<Tag> _tags;
        public IReadOnlyList<Tag> Tags => _tags;

        public TagCatalog(IEnumerable<Entry> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            foreach (Entry entry in entries)
            {
                if (entry == null || entry.id == 0 || !IsValidPath(entry.path))
                    throw new ArgumentException("Tags require a nonzero ID and a dot-separated path without empty or padded segments.");
                if (_byId.ContainsKey(entry.id) || _byPath.ContainsKey(entry.path))
                    throw new ArgumentException("Duplicate tag ID or path: " + entry.path);
                var tag = new Tag(entry.id, entry.path);
                _byId.Add(tag.Id, tag);
                _byPath.Add(tag.FullTagName, tag);
            }
            var sorted = new List<Tag>(_byId.Values);
            sorted.Sort((a, b) => StringComparer.Ordinal.Compare(a.FullTagName, b.FullTagName));
            foreach (Tag tag in sorted)
            {
                int separator = tag.FullTagName.LastIndexOf('.');
                if (separator < 0) continue;
                string parentPath = tag.FullTagName.Substring(0, separator);
                if (!_byPath.TryGetValue(parentPath, out Tag parent))
                    throw new ArgumentException("Missing tag parent: " + parentPath);
                tag.ParentTag = parent;
                parent.AddChild(tag);
            }
            _tags = sorted.AsReadOnly();
        }

        public Tag Find(int id) => _byId.TryGetValue(id, out Tag tag) ? tag : null;
        public Tag Find(string path) => path != null && _byPath.TryGetValue(path, out Tag tag) ? tag : null;

        public static bool IsValidPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            foreach (string segment in path.Split('.'))
                if (string.IsNullOrWhiteSpace(segment) || segment != segment.Trim()) return false;
            return true;
        }
    }

    /// <summary>The Unity loader supplies production data; scopes support isolated tools and tests.</summary>
    public static class TagRegistry
    {
        private static TagCatalog _current;
        private static Func<TagCatalog> _loader;
        public static TagCatalog Current => _current ?? (_current = _loader != null
            ? _loader() : new TagCatalog(Array.Empty<TagCatalog.Entry>()));

        public static void ConfigureLoader(Func<TagCatalog> loader)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _current = null;
        }

        public static void Reload()
        {
            if (_loader == null) return;
            TagCatalog replacement = _loader(); // Keep the last valid catalog if validation fails.
            _current = replacement;
        }

        public static IDisposable UseCatalog(TagCatalog catalog)
        {
            var scope = new CatalogScope(_current);
            _current = catalog ?? throw new ArgumentNullException(nameof(catalog));
            return scope;
        }

        private sealed class CatalogScope : IDisposable
        {
            private readonly TagCatalog _previous;
            private bool _disposed;
            public CatalogScope(TagCatalog previous) { _previous = previous; }
            public void Dispose()
            {
                if (_disposed) return;
                _current = _previous;
                _disposed = true;
            }
        }
    }
}
