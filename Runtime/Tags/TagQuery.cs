using System;
using System.Collections.Generic;

namespace CombatSample.Tags
{
    public abstract class TagQueryBase
    {
        public abstract bool Match(TagContainer container);
    }

    public enum ConditionMatchType { AnyConditionMatches, AllConditionsMatches, NoConditionsMatch }

    public abstract class TagQueryCondition : TagQueryBase
    {
        // Explicit requirements, not a TagContainer: no implicit ancestors are added here.
        public List<Tag> TagsToMatch { get; set; } = new List<Tag>();
        protected TagQueryCondition(params Tag[] tags)
        {
            if (tags == null) throw new ArgumentNullException(nameof(tags));
            TagsToMatch.AddRange(tags);
        }
        protected bool Evaluate(TagContainer container, ConditionMatchType type)
        {
            if (container == null) throw new ArgumentNullException(nameof(container));
            if (TagsToMatch == null || TagsToMatch.Exists(tag => tag == null))
                throw new InvalidOperationException("Query requirements must contain valid tags.");
            foreach (Tag tag in TagsToMatch)
            {
                bool present = container.HasTag(tag);
                if (type == ConditionMatchType.AnyConditionMatches && present) return true;
                if (type == ConditionMatchType.AllConditionsMatches && !present) return false;
                if (type == ConditionMatchType.NoConditionsMatch && present) return false;
            }
            return type != ConditionMatchType.AnyConditionMatches;
        }
    }

    public sealed class QueryMatchesAny : TagQueryCondition
    {
        public QueryMatchesAny(params Tag[] tags) : base(tags) { }
        public override bool Match(TagContainer container) => Evaluate(container, ConditionMatchType.AnyConditionMatches);
    }
    public sealed class QueryMatchesAll : TagQueryCondition
    {
        public QueryMatchesAll(params Tag[] tags) : base(tags) { }
        public override bool Match(TagContainer container) => Evaluate(container, ConditionMatchType.AllConditionsMatches);
    }
    public sealed class QueryMatchesNone : TagQueryCondition
    {
        public QueryMatchesNone(params Tag[] tags) : base(tags) { }
        public override bool Match(TagContainer container) => Evaluate(container, ConditionMatchType.NoConditionsMatch);
    }

    public sealed class TagQuery : TagQueryBase
    {
        private readonly ConditionMatchType _type;
        private readonly List<TagQueryBase> _conditions = new List<TagQueryBase>();
        public TagQuery(ConditionMatchType type)
        {
            if (!Enum.IsDefined(typeof(ConditionMatchType), type)) throw new ArgumentOutOfRangeException(nameof(type));
            _type = type;
        }
        public void AddCondition(TagQueryBase condition)
        {
            if (condition == null) throw new ArgumentNullException(nameof(condition));
            if (condition == this || condition is TagQuery query && query.Contains(this))
                throw new ArgumentException("Queries cannot contain cycles.", nameof(condition));
            _conditions.Add(condition);
        }
        private bool Contains(TagQuery target)
        {
            foreach (var condition in _conditions)
                if (condition == target || condition is TagQuery query && query.Contains(target)) return true;
            return false;
        }
        public override bool Match(TagContainer container)
        {
            if (container == null) throw new ArgumentNullException(nameof(container));
            foreach (var condition in _conditions)
            {
                bool matches = condition.Match(container);
                if (_type == ConditionMatchType.AnyConditionMatches && matches) return true;
                if (_type == ConditionMatchType.AllConditionsMatches && !matches) return false;
                if (_type == ConditionMatchType.NoConditionsMatch && matches) return false;
            }
            return _type != ConditionMatchType.AnyConditionMatches;
        }
        public static TagQuery Any(params TagQueryBase[] conditions) => Create(ConditionMatchType.AnyConditionMatches, conditions);
        public static TagQuery All(params TagQueryBase[] conditions) => Create(ConditionMatchType.AllConditionsMatches, conditions);
        public static TagQuery None(params TagQueryBase[] conditions) => Create(ConditionMatchType.NoConditionsMatch, conditions);
        private static TagQuery Create(ConditionMatchType type, TagQueryBase[] conditions)
        {
            if (conditions == null) throw new ArgumentNullException(nameof(conditions));
            var query = new TagQuery(type);
            foreach (var condition in conditions) query.AddCondition(condition);
            return query;
        }
    }
}
