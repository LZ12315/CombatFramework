#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Completes native-looking Copy/Paste for the three supported authoring list families.</summary>
[InitializeOnLoad]
internal static class AuthoringListClipboard
{
    internal enum Kind { Conditions, CancelRules, Effects }
    private const string Prefix = "CombatSample.AuthoringList/v2:";
    private const string SessionKey = "CombatSample.AuthoringListClipboard.Session";

    [Serializable]
    private sealed class Snapshot
    {
        public string session;
        public Kind kind;
        public string data;
        public string[] types;
    }

    // Also invalidates outer list heights when a nested Conditions list changes.
    internal static int Revision { get; private set; }
    static AuthoringListClipboard() => Undo.undoRedoPerformed += InvalidateViews;

    private static string Session
    {
        get
        {
            string value = SessionState.GetString(SessionKey, string.Empty);
            if (string.IsNullOrEmpty(value)) SessionState.SetString(SessionKey, value = Guid.NewGuid().ToString("N"));
            return value;
        }
    }

    private static bool TryKind(Type elementType, out Kind kind)
    {
        if (elementType == typeof(ActionCondition)) { kind = Kind.Conditions; return true; }
        if (elementType == typeof(CancelRule)) { kind = Kind.CancelRules; return true; }
        if (elementType == typeof(ImpactEffectConfig)) { kind = Kind.Effects; return true; }
        kind = default;
        return false;
    }

    internal static bool HandleHeader(Rect header, SerializedProperty property, Type elementType) =>
        HandleMenu(header, property, elementType, -1);

    // The header acts on the whole list. A row menu copies or replaces only that element.
    internal static bool HandleMenu(Rect header, SerializedProperty property, Type elementType,
        int index, Action<GenericMenu> extraItems = null)
    {
        if (Event.current.type != EventType.ContextClick || !header.Contains(Event.current.mousePosition) ||
            !TryKind(elementType, out Kind kind)) return false;
        Event.current.Use();
        try
        {
            // Settle the Inspector's buffered edits before a deferred menu callback uses a fresh view.
            var source = property.serializedObject;
            Object owner = source.targetObject;
            string path = property.propertyPath;
            bool editable = GUI.enabled && property.editable;
            bool multiple = source.isEditingMultipleObjects;
            source.ApplyModifiedProperties();
            string observed = EditorJsonUtility.ToJson(owner);
            var menu = new GenericMenu();
            bool readable = !multiple && !SerializationUtility.HasManagedReferencesWithMissingTypes(owner);
            if (readable) menu.AddItem(new GUIContent("Copy"), false, () => Execute(false));
            else menu.AddDisabledItem(new GUIContent("Copy"));
            if (readable && editable && CanWrite(owner) && CanPaste(kind, EditorGUIUtility.systemCopyBuffer, index >= 0))
                menu.AddItem(new GUIContent("Paste"), false, () => Execute(true));
            else menu.AddDisabledItem(new GUIContent("Paste"));
            if (!multiple && editable && CanWrite(owner) && extraItems != null)
            {
                menu.AddSeparator("");
                extraItems(menu);
            }
            menu.ShowAsContext();

            void Execute(bool paste)
            {
                // Cancel conservatively after ANY host edit (including Undo, removal or reordering).
                // A property path alone can otherwise identify a different list at the same array index.
                try
                {
                    if (owner == null || !string.Equals(observed, EditorJsonUtility.ToJson(owner), StringComparison.Ordinal))
                    {
                        Debug.LogWarning("The list changed while its menu was open. Open the menu again.");
                        return;
                    }
                    using var fresh = new SerializedObject(owner);
                    SerializedProperty current = fresh.FindProperty(path);
                    if (current == null) return;
                    string error = string.Empty;
                    bool success = paste
                        ? editable && Paste(current, kind, EditorGUIUtility.systemCopyBuffer, out error, index)
                        : Copy(current, kind, out error, index);
                    if (!success && !string.IsNullOrEmpty(error)) Debug.LogWarning(error, owner);
                }
                catch (Exception exception) { Debug.LogWarning($"Cannot use list menu: {exception.Message}", owner); }
            }
        }
        catch (Exception exception) { Debug.LogWarning($"Cannot open list menu: {exception.Message}"); }
        return true;
    }

    internal static bool Copy(SerializedProperty property, Kind kind, out string error, int index = -1)
    {
        if (!TryCreateSnapshot(property, kind, out string text, out error, index)) return false;
        try
        {
            // Only publish once the complete snapshot has succeeded. Do not cache a fallback:
            // empty/unavailable or externally replaced clipboard contents must never paste old data.
            EditorGUIUtility.systemCopyBuffer = text;
            return true;
        }
        catch (Exception exception) { error = $"Cannot copy list: {exception.Message}"; return false; }
    }

    internal static bool TryCreateSnapshot(SerializedProperty property, Kind kind, out string text, out string error, int index = -1)
    {
        text = null;
        error = string.Empty;
        AuthoringListClipboardPayload payload = null;
        try
        {
            if (!Validate(property, out error)) return false;
            Object owner = property.serializedObject.targetObject;
            string path = property.propertyPath;
            property.serializedObject.ApplyModifiedProperties();
            using var fresh = new SerializedObject(owner);
            SerializedProperty list = fresh.FindProperty(path);
            if (!Validate(list, out error)) return false;
            if (index >= list.arraySize) { error = "The selected row no longer exists."; return false; }
            payload = CreatePayload();
            var items = payload.Items(kind);
            int end = index < 0 ? list.arraySize : index + 1;
            for (int i = Math.Max(0, index); i < end; i++)
            {
                SerializedProperty element = list.GetArrayElementAtIndex(i);
                items.Add(kind switch
                {
                    Kind.Conditions => (ActionCondition)element.managedReferenceValue,
                    Kind.CancelRules => (CancelRule)element.boxedValue,
                    Kind.Effects => (ImpactEffectConfig)element.managedReferenceValue,
                    _ => throw new ArgumentOutOfRangeException(nameof(kind)),
                });
            }
            // Serialize the entire list in one host, not each element independently. This preserves
            // nested references and sharing/cycles WITHIN the copied graph, without linking to its source.
            // This clipboard is session-local: preserve live Object references by instance ID.
            // EditorJsonUtility drops references to unsaved objects while exporting asset-style data.
            string data = JsonUtility.ToJson(payload);
            using var serializedPayload = new SerializedObject(payload);
            var types = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<long>();
            SerializedProperty iterator = serializedPayload.GetIterator();
            bool enter = true;
            while (iterator.Next(enter))
            {
                enter = true;
                if (iterator.propertyType != SerializedPropertyType.ManagedReference) continue;
                object value = iterator.managedReferenceValue;
                enter = value != null && visited.Add(iterator.managedReferenceId);
                if (value != null) types.Add(value.GetType().AssemblyQualifiedName);
            }
            var snapshot = new Snapshot { session = Session, kind = kind, data = data, types = new List<string>(types).ToArray() };
            text = Prefix + JsonUtility.ToJson(snapshot);
            return true;
        }
        catch (Exception exception) { error = $"Cannot copy list: {exception.Message}"; return false; }
        finally { if (payload != null) Object.DestroyImmediate(payload); }
    }

    internal static bool CanPaste(Kind kind, string text, bool singleItem = false)
    {
        bool valid = TryRead(kind, text, out var payload, out _);
        if (valid) valid = !singleItem || payload.Items(kind).Count == 1;
        if (payload != null) Object.DestroyImmediate(payload);
        return valid;
    }

    internal static bool Paste(SerializedProperty property, Kind kind, string text, out string error, int index = -1)
    {
        error = string.Empty;
        AuthoringListClipboardPayload payload = null;
        try
        {
            if (!Validate(property, out error) || !property.editable) return false;
            Object owner = property.serializedObject.targetObject;
            if (!CanWrite(owner)) { error = "Finish the current Timeline edit before pasting."; return false; }
            if (!TryRead(kind, text, out payload, out error)) return false;
            // Flush unrelated pending fields before opening a new staging buffer. They are not part
            // of Paste's Undo group and must not be silently discarded by SerializedObject.Update().
            string path = property.propertyPath;
            property.serializedObject.ApplyModifiedProperties();
            using var staged = new SerializedObject(owner);
            SerializedProperty list = staged.FindProperty(path);
            if (!Validate(list, out error)) return false;
            var items = payload.Items(kind);
            if (index < 0)
            {
                if (list.arraySize == 0 && items.Count == 0) return true;
                list.ClearArray();
                list.arraySize = items.Count;
            }
            else if (index >= list.arraySize || items.Count != 1)
            {
                error = "Paste a single item into an existing row.";
                return false;
            }
            for (int i = 0; i < items.Count; i++)
            {
                SerializedProperty element = list.GetArrayElementAtIndex(index < 0 ? i : index);
                if (kind == Kind.CancelRules) element.boxedValue = items[i];
                else element.managedReferenceValue = items[i];
            }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Paste");
            try
            {
                Undo.RegisterCompleteObjectUndo(owner, "Paste");
                staged.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(owner);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
            Undo.CollapseUndoOperations(group);
            if (owner is ActionAsset action && action == ActionEditorContext.Shared.CurrentAction?.Owner)
                ActionEditorContext.Shared.QueueBindingChange(ActionEditorContext.Shared.CurrentAction, ActionEditorChangeFlags.Content);
            InvalidateViews();
            return true;
        }
        catch (Exception exception) { error = $"Cannot paste list: {exception.Message}"; return false; }
        finally { if (payload != null) Object.DestroyImmediate(payload); }
    }

    private static bool Validate(SerializedProperty property, out string error)
    {
        error = string.Empty;
        if (property == null || !property.isArray || property.propertyType == SerializedPropertyType.String)
        { error = "The list is no longer available."; return false; }
        if (property.serializedObject.isEditingMultipleObjects)
        { error = "Select one object to copy or paste a list."; return false; }
        if (SerializationUtility.HasManagedReferencesWithMissingTypes(property.serializedObject.targetObject))
        { error = "Resolve missing managed-reference types before copying or pasting this object's lists."; return false; }
        return true;
    }

    internal static bool CanWrite(Object owner) => owner != null &&
        !(owner is ActionAsset action && action == ActionEditorContext.Shared.CurrentAction?.Owner && ActionEditorInteractionGate.IsActive);

    private static AuthoringListClipboardPayload CreatePayload()
    {
        var value = ScriptableObject.CreateInstance<AuthoringListClipboardPayload>();
        value.hideFlags = HideFlags.HideAndDontSave;
        return value;
    }

    private static bool TryRead(Kind kind, string text, out AuthoringListClipboardPayload payload, out string error)
    {
        payload = null;
        error = "The clipboard does not contain a compatible list.";
        try
        {
            if (string.IsNullOrEmpty(text) || !text.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            var snapshot = JsonUtility.FromJson<Snapshot>(text.Substring(Prefix.Length));
            if (snapshot == null || snapshot.session != Session || snapshot.kind != kind || string.IsNullOrEmpty(snapshot.data) || snapshot.types == null)
                return false;
            foreach (string name in snapshot.types)
            {
                if (string.IsNullOrEmpty(name) || Type.GetType(name, false) == null)
                { error = "A copied type is no longer available. Copy the list again."; return false; }
            }
            payload = CreatePayload();
            JsonUtility.FromJsonOverwrite(snapshot.data, payload);
            payload.hideFlags = HideFlags.HideAndDontSave;
            if (payload.Items(kind) == null || SerializationUtility.HasManagedReferencesWithMissingTypes(payload))
            { error = "The copied list contains missing types."; return false; }
            error = string.Empty;
            return true;
        }
        catch (Exception exception) { error = $"Cannot read copied list: {exception.Message}"; return false; }
    }

    internal static void InvalidateViews()
    {
        Revision++;
        InternalEditorUtility.RepaintAllViews();
    }
}
#endif
