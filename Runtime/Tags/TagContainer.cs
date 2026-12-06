using System;
using System.Collections.Generic;

namespace CombatSample.Tags
{
    public enum TagChangedEvent { TagAdded, TagRemoved, TagCounterIncreased, TagCounterDecreased }

    public sealed class TagChangedEventArgs : EventArgs
    {
        public Tag Tag { get; }
        public TagChangedEvent Event { get; }
        public int PreviousCount { get; }
        public int CurrentCount { get; }
        internal TagChangedEventArgs(Tag tag, int previous, int current)
        {
            Tag = tag; PreviousCount = previous; CurrentCount = current;
            Event = previous == 0 ? TagChangedEvent.TagAdded : current == 0 ? TagChangedEvent.TagRemoved :
                current > previous ? TagChangedEvent.TagCounterIncreased : TagChangedEvent.TagCounterDecreased;
        }
    }

    /// <summary>Hierarchical counts. A leaf is a present tag with no present descendants.</summary>
    public sealed class TagContainer
    {
        private readonly Dictionary<int, int> _counts = new Dictionary<int, int>();
        private readonly Dictionary<int, Tag> _tags = new Dictionary<int, Tag>();
        private readonly Queue<TagChangedEventArgs> _changes = new Queue<TagChangedEventArgs>();
        private bool _notifying;
        public IReadOnlyCollection<Tag> Tags => _tags.Values;
        /// <summary>Actual changed nodes, delivered after the complete mutation. Reentrant changes queue FIFO.</summary>
        public event EventHandler<TagChangedEventArgs> TagChanged;

        public TagContainer() { }
        public TagContainer(params Tag[] initialTags) : this((IEnumerable<Tag>)initialTags) { }
        public TagContainer(IEnumerable<Tag> initialTags)
        {
            if (initialTags == null) return;
            foreach (Tag tag in initialTags) AddTag(tag);
        }

        public void AddTag(Tag tag)
        {
            // Check overflow before touching any node, so failure cannot leave a partial chain.
            for (Tag cursor = tag; cursor != null; cursor = cursor.ParentTag)
                if (GetTagCount(cursor) == int.MaxValue) throw new OverflowException("Tag counter overflow.");
            for (Tag cursor = tag; cursor != null; cursor = cursor.ParentTag)
            {
                int count = GetTagCount(cursor);
                _counts[cursor.Id] = checked(count + 1);
                _tags[cursor.Id] = cursor;
                Record(cursor, count, count + 1);
            }
            Notify();
        }

        public bool RemoveTag(Tag tag)
        {
            if (!HasTag(tag)) return false;
            for (Tag cursor = tag; cursor != null; cursor = cursor.ParentTag)
            {
                int previous = GetTagCount(cursor);
                int remaining = previous - 1;
                // Existing assets rely on ancestors remaining present while descendants exist,
                // including an explicit removal request for an implicitly held ancestor.
                if (remaining <= 0 && !IsLeafTagInContainer(cursor)) remaining = 1;
                if (remaining > 0) _counts[cursor.Id] = remaining;
                else { _counts.Remove(cursor.Id); _tags.Remove(cursor.Id); }
                Record(cursor, previous, Math.Max(0, remaining));
            }
            Notify();
            return true;
        }

        /// <summary>Compatibility subtree clear: ancestors outside the subtree retain their counts.</summary>
        public bool RemoveTagCompletely(Tag tag)
        {
            if (!HasTag(tag)) return false;
            var remove = new List<int>();
            foreach (Tag item in _tags.Values)
                if (item.Matches(tag)) remove.Add(item.Id);
            foreach (int id in remove) { Record(_tags[id], _counts[id], 0); _counts.Remove(id); _tags.Remove(id); }
            Notify();
            return true;
        }

        public int GetTagCount(Tag tag) => tag != null && _counts.TryGetValue(tag.Id, out int count) ? count : 0;
        public bool HasTag(Tag tag) => GetTagCount(tag) > 0;
        // Containers include ancestors. Sibling containers can therefore share a parent in HasAny.
        public bool HasAny(TagContainer other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            foreach (Tag tag in other.Tags) if (HasTag(tag)) return true;
            return false;
        }
        public bool HasAll(TagContainer other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            foreach (Tag tag in other.Tags) if (!HasTag(tag)) return false;
            return true;
        }
        public bool IsLeafTagInContainer(Tag tag)
        {
            if (!HasTag(tag)) return false;
            foreach (Tag item in _tags.Values)
                if (item.Id != tag.Id && item.Matches(tag)) return false;
            return true;
        }
        public void ClearTags()
        {
            foreach (Tag tag in _tags.Values) Record(tag, _counts[tag.Id], 0);
            _counts.Clear(); _tags.Clear();
            Notify();
        }

        private void Record(Tag tag, int previous, int current)
        {
            if (previous != current && TagChanged != null) _changes.Enqueue(new TagChangedEventArgs(tag, previous, current));
        }

        private void Notify()
        {
            if (_notifying) return;
            _notifying = true;
            List<Exception> errors = null;
            try
            {
                while (_changes.Count > 0)
                {
                    var change = _changes.Dequeue();
                    var handlers = TagChanged;
                    if (handlers == null) continue;
                    foreach (EventHandler<TagChangedEventArgs> handler in handlers.GetInvocationList())
                        try { handler(this, change); }
                        catch (Exception error) { (errors ?? (errors = new List<Exception>())).Add(error); }
                }
            }
            finally { _notifying = false; }
            // Mutations are committed; a broken observer must not starve other observers.
            if (errors != null) throw new AggregateException("Tag changes committed, but a TagChanged listener failed.", errors);
        }
    }
}
