using System;
using UnityEngine;

namespace CombatSample.Tags
{
    [Serializable]
    public sealed class TagReference
    {
        // This serialized name and type intentionally preserve existing assets and NodeCanvas data.
        [SerializeField] private int TagId;
        public int Id => TagId;
        public bool IsEmpty => TagId == 0;
        public TagReference() { }
        public TagReference(int id) { TagId = id; }
        public Tag GetTag() => Tag.GetTagFromId(TagId);
        public void SetId(int id) => TagId = id;

        public override string ToString()
        {
            if (IsEmpty) return "None";
            try
            {
                return GetTag()?.FullTagName ?? $"Missing({TagId})";
            }
            catch (Exception)
            {
                // Debugger inspection must remain safe while the catalog is unavailable.
                return $"TagReference({TagId})";
            }
        }
    }
}
