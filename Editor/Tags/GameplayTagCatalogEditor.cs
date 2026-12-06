using UnityEditor;
using UnityEngine;
using System.Linq;

namespace CombatSample.Tags.Editor
{
    [CustomEditor(typeof(GameplayTagCatalog))]
    public sealed class GameplayTagCatalogEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var catalog = (GameplayTagCatalog)target;
            bool active = GameplayTagCatalogEditing.Sources().Contains(catalog);
            if (!active)
                EditorGUILayout.HelpBox("This asset is not loaded at runtime. Place it under Resources/Tags to edit it in the Tag Manager.", MessageType.Warning);
            else
            {
                try { EditorGUILayout.LabelField("Tag Nodes", catalog.Build().Tags.Count.ToString()); }
                catch (System.Exception error) { EditorGUILayout.HelpBox(error.Message, MessageType.Error); }
                EditorGUILayout.HelpBox("Search, add, rename, or delete tags in the Gameplay Tags window. Renames preserve IDs; changes take effect on Save.", MessageType.Info);
            }
            if (GUILayout.Button("Open Tag Manager"))
            {
                if (active) GameplayTagManagerWindow.OpenCatalog(catalog);
                else GameplayTagManagerWindow.Open();
            }
        }
    }
}
