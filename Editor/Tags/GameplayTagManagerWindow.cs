using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace CombatSample.Tags.Editor
{
    // Native-first tag manager layout inspired by Unity 2022.3 Hierarchy & TreeView:
    // https://docs.unity3d.com/2022.3/Documentation/Manual/Hierarchy.html
    // https://docs.unity3d.com/2022.3/Documentation/Manual/TreeViewAPI.html
    // https://www.foundations.unity.com/patterns/content-organization
    public sealed class GameplayTagManagerWindow : EditorWindow, IHasCustomMenu
    {
        [SerializeField] private GameplayTagCatalog _source;
        [SerializeField] private GameplayTagCatalog _draft;
        [SerializeField] private string _baseline;
        [SerializeField] private TreeViewState _treeState;
        [SerializeField] private string _search = "";
        [SerializeField] private int _selectedId;
        [SerializeField] private List<int> _expandedBeforeSearch;
        [SerializeField] private List<int> _treeTagIds = new List<int>();
        private TagTree _tree;
        private SearchField _searchField;
        private string _error;
        private GameplayTagCatalog[] _sources = Array.Empty<GameplayTagCatalog>();
        private Dictionary<int, string[]> _sharedCatalogs = new Dictionary<int, string[]>();
        private Rect _treeRect;
        private Rect _addButtonRect;
        private int _pendingFrameTagId;
        private PendingInput _pendingInput;
        private const string LastCatalogKey = "CombatSample.Tags.LastCatalog";

        private sealed class PendingInput
        {
            public readonly Tag Context;
            public readonly bool Rename;
            public readonly Rect Anchor;
            public PendingInput(Tag context, bool rename, Rect anchor)
            {
                Context = context;
                Rename = rename;
                Anchor = anchor;
            }
        }

        [MenuItem("Tools/CombatSample/Gameplay Tags")]
        public static void Open() => Open(0);

        public static void Open(int tagId)
        {
            var window = GetWindow<GameplayTagManagerWindow>();
            window.titleContent = new GUIContent("Gameplay Tags");
            window.minSize = new Vector2(380, 260);
            window.Show();
            window.Focus();
            if (tagId != 0)
            {
                try
                {
                    if (window._draft == null || window._draft.Build().Find(tagId) == null)
                    {
                        var owner = GameplayTagCatalogEditing.Sources().FirstOrDefault(asset => asset.Build().Find(tagId) != null);
                        if (owner != null && !window.SwitchTo(owner)) return;
                    }
                    window.Reveal(tagId);
                    window._pendingFrameTagId = tagId;
                }
                catch (Exception error) { window._error = error.Message; }
            }
        }

        public static void OpenCatalog(GameplayTagCatalog source)
        {
            Open();
            var window = GetWindow<GameplayTagManagerWindow>();
            window.SwitchTo(source);
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("Gameplay Tags");
            minSize = new Vector2(380, 260);
            saveChangesMessage = "The tag catalog has unsaved changes. Save to update tag pickers and the runtime catalog.";
            _treeState = _treeState ?? new TreeViewState();
            _searchField = new SearchField();
            _sources = GameplayTagCatalogEditing.Sources();
            Undo.undoRedoPerformed += Refresh;
            EditorApplication.projectChanged += ProjectChanged;
            if (_draft == null) LoadSource();
            else Refresh();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= Refresh;
            EditorApplication.projectChanged -= ProjectChanged;
        }

        private void OnDestroy()
        {
            if (_draft == null) return;
            Undo.ClearUndo(_draft);
            DestroyImmediate(_draft);
        }

        private void ProjectChanged()
        {
            _sources = GameplayTagCatalogEditing.Sources();
            if (!hasUnsavedChanges && (_source == null || !_sources.Contains(_source) || GameplayTagCatalogEditing.Snapshot(_source) != _baseline))
                LoadSource();
            else
                Refresh();
        }

        private void LoadSource()
        {
            if (_draft != null) { Undo.ClearUndo(_draft); DestroyImmediate(_draft); }
            _sources = GameplayTagCatalogEditing.Sources();
            if (_source == null || !_sources.Contains(_source))
            {
                string lastPath = AssetDatabase.GUIDToAssetPath(SessionState.GetString(LastCatalogKey, ""));
                _source = _sources.FirstOrDefault(asset => AssetDatabase.GetAssetPath(asset) == lastPath)
                    ?? Resources.Load<GameplayTagCatalog>(GameplayTagCatalog.ResourcePath) ?? _sources.FirstOrDefault();
            }
            _draft = _source == null ? null : GameplayTagCatalogEditing.CreateDraft(_source);
            _baseline = _source == null ? null : GameplayTagCatalogEditing.Snapshot(_source);
            _error = null;
            hasUnsavedChanges = false;
            Refresh();
        }

        private bool ResolveUnsavedChanges()
        {
            if (!hasUnsavedChanges) return true;
            int choice = EditorUtility.DisplayDialogComplex("Unsaved Tag Changes", "Save changes to the current catalog before switching?", "Save", "Cancel", "Discard");
            if (choice == 1) return false;
            if (choice == 0)
                try { SaveChanges(); }
                catch (Exception) { return false; }
            return true;
        }

        internal bool SwitchTo(GameplayTagCatalog source)
        {
            if (source == _source) return true;
            if (source == null || !GameplayTagCatalogEditing.Sources().Contains(source))
            { _error = "Select a tag catalog located under Resources/Tags."; return false; }
            if (!ResolveUnsavedChanges()) return false;
            _source = source;
            SessionState.SetString(LastCatalogKey, AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source)));
            _selectedId = 0;
            _search = "";
            _treeState = new TreeViewState();
            _treeTagIds.Clear();
            _tree = null;
            _expandedBeforeSearch = null;
            LoadSource();
            return true;
        }

        private void Refresh()
        {
            if (_draft != null)
            {
                hasUnsavedChanges = GameplayTagCatalogEditing.Snapshot(_draft) != _baseline;
                try
                {
                    var catalog = _draft.Build();
                    _sharedCatalogs = _source != null
                        ? GameplayTagCatalogEditing.SharedCatalogNames(catalog, GameplayTagCatalogEditing.OtherSources(_source))
                        : new Dictionary<int, string[]>();
                    if (_tree == null) _tree = new TagTree(_treeState, this);
                    _tree.SetCatalog(catalog, _search, _sharedCatalogs);
                    if (!string.IsNullOrWhiteSpace(_search)) _tree.ExpandAll();
                    _error = null;
                }
                catch (Exception error) { _tree = null; _sharedCatalogs.Clear(); _error = error.Message; }
            }
            else
            {
                _tree = null;
                _sharedCatalogs.Clear();
            }
            Repaint();
        }

        public override void SaveChanges()
        {
            try
            {
                if (_source == null || _draft == null) throw new InvalidOperationException("Cannot save draft because the source catalog asset is missing.");
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode before saving the tag catalog.");
                if (!GameplayTagCatalogEditing.Sources().Contains(_source))
                    throw new InvalidOperationException("The source catalog moved outside Resources/Tags. Reload before editing.");
                GameplayTagCatalogEditing.Commit(_draft, _source, _baseline, GameplayTagCatalogEditing.OtherSources(_source));
                _baseline = GameplayTagCatalogEditing.Snapshot(_source);
                TagRegistry.Reload();
                _error = null;
                base.SaveChanges();
            }
            catch (Exception error) { _error = error.Message; Repaint(); throw; }
        }

        private void SaveFromToolbar()
        {
            try { SaveChanges(); }
            catch (Exception) { /* The error remains visible; native close/save must receive exceptions. */ }
        }

        public override void DiscardChanges()
        {
            LoadSource();
            base.DiscardChanges();
        }

        public void AddItemsToMenu(GenericMenu menu)
        {
            if (_tree != null)
            {
                menu.AddItem(new GUIContent("Expand All"), false, () => _tree?.ExpandAll());
                menu.AddItem(new GUIContent("Collapse All"), false, () => _tree?.CollapseAll());
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("Expand All"));
                menu.AddDisabledItem(new GUIContent("Collapse All"));
            }
            menu.AddSeparator("");
            if (_source != null) menu.AddItem(new GUIContent("Ping Catalog Asset"), false, () => EditorGUIUtility.PingObject(_source));
            else menu.AddDisabledItem(new GUIContent("Ping Catalog Asset"));
            if (hasUnsavedChanges)
                menu.AddItem(new GUIContent("Discard Unsaved Changes..."), false, () => {
                    if (EditorUtility.DisplayDialog("Discard Tag Changes", "Discard all unsaved tag edits in this window?", "Discard", "Cancel")) DiscardChanges();
                });
            else menu.AddDisabledItem(new GUIContent("Discard Unsaved Changes..."));
        }

        private void OnGUI()
        {
            if (Event.current.type == EventType.KeyDown && (Event.current.control || Event.current.command) && Event.current.keyCode == KeyCode.S)
            {
                if (hasUnsavedChanges && !EditorApplication.isPlayingOrWillChangePlaymode && _source != null)
                {
                    SaveFromToolbar();
                    Event.current.Use();
                }
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                DrawCatalogSelector();
                GUILayout.Space(4);
                string query = _searchField.OnToolbarGUI(_search, GUILayout.ExpandWidth(true));
                if (query != _search) SetSearch(query);
                using (new EditorGUI.DisabledScope(_source == null || _tree == null || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    Tag selectedTag = _tree?.Catalog?.Find(_selectedId);
                    string addTooltip = selectedTag != null
                        ? $"Add tag (child of '{selectedTag.TagName}' or root)"
                        : "Add Root Tag";
                    if (GUILayout.Button(new GUIContent("+", addTooltip), EditorStyles.toolbarButton, GUILayout.Width(24)))
                        OnToolbarAddClicked(selectedTag);
                    if (Event.current.type == EventType.Repaint)
                        _addButtonRect = GUILayoutUtility.GetLastRect();
                }
                using (new EditorGUI.DisabledScope(!hasUnsavedChanges || _source == null || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    string saveLabel = hasUnsavedChanges ? "Save*" : "Save";
                    string saveTooltip = hasUnsavedChanges
                        ? "Save Tag Catalog (Ctrl+S). Unsaved changes pending."
                        : "No unsaved changes";
                    if (GUILayout.Button(new GUIContent(saveLabel, saveTooltip), EditorStyles.toolbarButton, GUILayout.Width(48)))
                        SaveFromToolbar();
                }
            }

            if (EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("Read-only during Play Mode. Exit Play Mode to edit tag catalogs.", MessageType.Info);
            if (!string.IsNullOrEmpty(_error)) EditorGUILayout.HelpBox(_error, MessageType.Error);

            if (_source == null)
            {
                if (_draft == null)
                {
                    EditorGUILayout.HelpBox("No tag catalog found in Resources/Tags. Create one to add your first tag.", MessageType.Warning);
                    using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                        if (GUILayout.Button("Create Tag Catalog")) CreateSource();
                    return;
                }
                EditorGUILayout.HelpBox("The source catalog asset was removed. Your unsaved draft remains visible below; restore the asset to save, or discard the draft to reload.", MessageType.Warning);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Discard Draft & Reload", GUILayout.Width(160)))
                    {
                        if (EditorUtility.DisplayDialog("Discard Tag Changes", "Discard the unsaved draft and reload available catalogs?", "Discard", "Cancel"))
                            DiscardChanges();
                    }
                }
            }

            if (_tree == null) return;

            Rect treeRect = GUILayoutUtility.GetRect(0, 100000, 80, 100000, GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint) _treeRect = treeRect;

            _tree.OnGUI(treeRect);

            if (_tree.VisibleCount == 0)
                GUI.Label(new Rect(treeRect.x + 12, treeRect.y + 12, treeRect.width - 24, 40),
                    string.IsNullOrWhiteSpace(_search) ? "Click + in the toolbar to add your first tag." : "No matching tags.", EditorStyles.wordWrappedLabel);

            DrawStatusBar();

            if (Event.current.type == EventType.Repaint)
            {
                if (_pendingFrameTagId != 0 && treeRect.height > 1f)
                {
                    int targetId = _pendingFrameTagId;
                    _pendingFrameTagId = 0;
                    _tree.RevealTag(targetId);
                    Repaint();
                }
                if (_pendingInput != null)
                {
                    PendingInput input = _pendingInput;
                    _pendingInput = null;
                    ShowInputPopup(input);
                }
            }
        }

        private void OnToolbarAddClicked(Tag selectedTag)
        {
            if (selectedTag == null)
            {
                QueueInput(null, false, _addButtonRect);
                return;
            }
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent($"Add Child to '{selectedTag.TagName}'"), false, () => QueueInput(selectedTag, false));
            menu.AddItem(new GUIContent("Add Root Tag"), false, () => QueueInput(null, false, _addButtonRect));
            menu.DropDown(_addButtonRect);
        }

        private void DrawCatalogSelector()
        {
            string label = _source == null ? "Select Catalog" : _source.name;
            float maxWidth = Mathf.Clamp(position.width * 0.34f, 96f, 180f);
            if (!GUILayout.Button(new GUIContent(label, _source == null ? "Tag Catalog" : AssetDatabase.GetAssetPath(_source)),
                EditorStyles.toolbarDropDown, GUILayout.MinWidth(84), GUILayout.MaxWidth(maxWidth))) return;
            var menu = new GenericMenu();
            foreach (var source in _sources)
            {
                var asset = source;
                string path = AssetDatabase.GetAssetPath(asset);
                menu.AddItem(new GUIContent(path.Replace("/", " › ")), asset == _source, () => SwitchTo(asset));
            }
            menu.AddSeparator("");
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                menu.AddItem(new GUIContent("New Tag Catalog..."), false, CreateAdditionalSource);
            else menu.AddDisabledItem(new GUIContent("New Tag Catalog..."));
            menu.ShowAsContext();
        }

        private void CreateAdditionalSource()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !ResolveUnsavedChanges()) return;
            string path = EditorUtility.SaveFilePanelInProject("New Tag Catalog", "GameplayTags", "asset", "Save under a Resources/Tags folder.", "Assets/Resources/Tags");
            if (string.IsNullOrEmpty(path)) return;
            if (!path.Contains("/Resources/Tags/") || path.Contains("/Editor/"))
            { _error = "Catalogs must be saved under Resources/Tags and outside any Editor folder."; return; }
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            { _error = "An asset already exists at that path. Choose a different name."; return; }
            var asset = CreateInstance<GameplayTagCatalog>();
            try
            {
                AssetDatabase.CreateAsset(asset, path);
                AssetDatabase.SaveAssetIfDirty(asset);
                // The previous prompt already resolved the old draft; SwitchTo must not ask twice.
                if (hasUnsavedChanges) DiscardChanges();
                SwitchTo(asset);
            }
            catch (Exception error) { _error = error.Message; if (!EditorUtility.IsPersistent(asset)) DestroyImmediate(asset); }
        }

        private void DrawStatusBar()
        {
            Tag tag = _tree.Catalog.Find(_selectedId);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                int total = _tree.Catalog.Tags.Count;
                string text = tag?.FullTagName ?? (total == 1 ? "1 tag" : total + " tags");
                string tooltip = "";
                if (tag != null)
                {
                    tooltip = tag.FullTagName + "\nID: " + tag.Id + "\nCtrl+C to copy path; right-click for actions";
                    if (_sharedCatalogs.TryGetValue(tag.Id, out string[] sharedWith))
                        tooltip += "\nShared with: " + string.Join(", ", sharedWith);
                }
                GUILayout.Label(new GUIContent(text, tooltip), EditorStyles.miniLabel, GUILayout.ExpandWidth(true));
                if (tag != null && _sharedCatalogs.TryGetValue(tag.Id, out string[] shared))
                    GUILayout.Label(new GUIContent("Shared", "Shared with: " + string.Join(", ", shared)), EditorStyles.miniLabel, GUILayout.Width(42));
            }
        }

        private void SetSearch(string query)
        {
            bool wasSearching = !string.IsNullOrWhiteSpace(_search);
            bool searching = !string.IsNullOrWhiteSpace(query);
            if (!wasSearching && searching && _tree != null) _expandedBeforeSearch = _tree.GetExpanded().ToList();
            _search = query;
            Refresh();
            if (wasSearching && !searching && _expandedBeforeSearch != null && _tree != null) _tree.SetExpanded(_expandedBeforeSearch);
        }

        private void Reveal(int id)
        {
            if (_tree == null) return;
            SetSearch("");
            _selectedId = id;
            _tree.RevealTag(id);
            Repaint();
        }

        private void SelectPreservingSearch(int id)
        {
            if (_tree == null) return;
            _selectedId = id;
            if (id != 0 && _tree.ContainsVisibleTag(id))
                _tree.RevealTag(id);
            else
                _tree.SetSelection(Array.Empty<int>());
            Repaint();
        }

        private Rect ResolveAnchorRect(Tag context, Rect? explicitAnchor)
        {
            if (explicitAnchor.HasValue && explicitAnchor.Value.width > 0f)
                return explicitAnchor.Value;
            if (context != null && _tree != null && _tree.TryGetWindowAnchorRect(context.Id, _treeRect, out Rect rowAnchor))
                return rowAnchor;
            if (_addButtonRect.width > 0f)
                return _addButtonRect;
            return new Rect(12f, 24f, 160f, 18f);
        }

        private void QueueInput(Tag context, bool rename, Rect? explicitAnchor = null)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || _source == null) return;
            if (rename && context != null && _sharedCatalogs.TryGetValue(context.Id, out string[] sharedWith))
            {
                _error = $"'{context.FullTagName}' is shared with {string.Join(", ", sharedWith)} and cannot be renamed in this catalog alone.";
                Repaint();
                return;
            }
            _pendingInput = new PendingInput(context, rename, ResolveAnchorRect(context, explicitAnchor));
            Repaint();
        }

        private void ShowInputPopup(PendingInput input)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || _source == null) return;
            Tag context = input.Context;
            bool rename = input.Rename;
            string prefix = rename ? context.ParentTag?.FullTagName : context?.FullTagName;
            PopupWindow.Show(input.Anchor,
                new TagNamePopup(rename ? "Rename Tag" : "Add Tag", prefix, rename ? context.TagName : "", rename, value => {
                    try
                    {
                        if (EditorApplication.isPlayingOrWillChangePlaymode) return "Exit Play Mode before editing the tag catalog.";
                        string trimmed = value.Trim(' ', '\t');
                        int id;
                        var others = GameplayTagCatalogEditing.OtherSources(_source);
                        if (rename)
                        {
                            GameplayTagCatalogEditing.Rename(_draft, context.Id, trimmed, others);
                            id = context.Id;
                            Refresh();
                            if (!string.IsNullOrWhiteSpace(_search) && _tree != null && _tree.ContainsVisibleTag(id))
                                SelectPreservingSearch(id);
                            else
                                Reveal(id);
                        }
                        else
                        {
                            id = GameplayTagCatalogEditing.Add(_draft, string.IsNullOrEmpty(prefix) ? trimmed : prefix + "." + trimmed, others);
                            Refresh();
                            Reveal(id);
                        }
                        return null;
                    }
                    catch (Exception error) { return error.Message; }
                }));
        }

        private void Delete(Tag tag)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || _source == null) return;
            int count = _tree.Catalog.Tags.Count(item => GameplayTagCatalogEditing.IsInBranch(item.FullTagName, tag.FullTagName));
            string nodeWord = count == 1 ? "node" : "nodes";
            if (!EditorUtility.DisplayDialog("Delete Tag Branch",
                $"Remove {tag.FullTagName} and its children from this catalog ({count} {nodeWord})?\n\nShared tags used by other catalogs remain active. Tags unique to this catalog are retired; existing references keep their ID and display as Missing. You can undo before saving.",
                "Delete", "Cancel")) return;
            try
            {
                int parent = GameplayTagCatalogEditing.Remove(_draft, tag.Id, GameplayTagCatalogEditing.OtherSources(_source));
                Refresh();
                SelectPreservingSearch(parent);
            }
            catch (Exception error) { _error = error.Message; return; }
            // A row callback can rebuild the visible tree. Stop drawing the obsolete rows.
            if (Event.current != null) GUIUtility.ExitGUI();
        }

        private void CreateSource()
        {
            try
            {
                if (AssetDatabase.LoadMainAssetAtPath(GameplayTagCatalogEditing.AssetPath) != null)
                    throw new InvalidOperationException("An asset already exists at the default catalog path and will not be overwritten.");
                if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
                if (!AssetDatabase.IsValidFolder("Assets/Resources/Tags")) AssetDatabase.CreateFolder("Assets/Resources", "Tags");
                var asset = CreateInstance<GameplayTagCatalog>();
                AssetDatabase.CreateAsset(asset, GameplayTagCatalogEditing.AssetPath);
                AssetDatabase.SaveAssetIfDirty(asset);
                GameplayTagCatalog.ConfigureLoader();
                LoadSource();
            }
            catch (Exception error) { _error = error.Message; }
        }

        private sealed class TagTree : TreeView
        {
            private readonly GameplayTagManagerWindow _owner;
            private readonly Dictionary<int, int> _itemIds = new Dictionary<int, int>();
            private readonly Dictionary<int, Tag> _tags = new Dictionary<int, Tag>();
            private readonly Dictionary<int, Rect> _rowRects = new Dictionary<int, Rect>();
            private Dictionary<int, string[]> _sharedCatalogs = new Dictionary<int, string[]>();
            private string _query;
            internal TagCatalog Catalog { get; private set; }
            internal int VisibleCount => _tags.Count;

            internal TagTree(TreeViewState state, GameplayTagManagerWindow owner) : base(state)
            {
                _owner = owner;
                for (int i = 0; i < owner._treeTagIds.Count; i++) _itemIds[owner._treeTagIds[i]] = i + 1;
                rowHeight = 22;
                showAlternatingRowBackgrounds = false;
                showBorder = false;
            }

            internal void SetCatalog(TagCatalog catalog, string query, Dictionary<int, string[]> sharedCatalogs)
            {
                Catalog = catalog;
                _query = query;
                _sharedCatalogs = sharedCatalogs ?? new Dictionary<int, string[]>();
                Reload();
            }

            internal bool ContainsVisibleTag(int tagId) =>
                _itemIds.TryGetValue(tagId, out int itemId) && _tags.ContainsKey(itemId);

            internal bool TryGetWindowAnchorRect(int tagId, Rect treeRect, out Rect anchor)
            {
                if (_rowRects.TryGetValue(tagId, out Rect rowRect))
                {
                    float y = treeRect.y + rowRect.y - state.scrollPos.y;
                    y = Mathf.Clamp(y, treeRect.y, Mathf.Max(treeRect.y, treeRect.yMax - rowHeight));
                    float x = treeRect.x + Mathf.Min(rowRect.x + 24f, Mathf.Max(8f, treeRect.width - 280f));
                    anchor = new Rect(x, y, Mathf.Min(180f, treeRect.width), rowHeight);
                    return true;
                }
                anchor = default;
                return false;
            }

            protected override TreeViewItem BuildRoot()
            {
                var root = new TreeViewItem(0, -1, "Root") { children = new List<TreeViewItem>() };
                _tags.Clear();
                _rowRects.Clear();
                var visible = GameplayTagCatalogEditing.Filter(Catalog, _query);
                var nodes = new Dictionary<int, TreeViewItem>();
                foreach (Tag tag in Catalog.Tags)
                {
                    if (!_itemIds.TryGetValue(tag.Id, out int itemId))
                    {
                        _owner._treeTagIds.Add(tag.Id);
                        _itemIds[tag.Id] = itemId = _owner._treeTagIds.Count;
                    }
                    if (!visible.Contains(tag.Id)) continue;
                    var node = new TreeViewItem(itemId, 0, tag.TagName);
                    nodes.Add(tag.Id, node);
                    _tags.Add(itemId, tag);
                    if (tag.ParentTag == null) root.AddChild(node);
                    else nodes[tag.ParentTag.Id].AddChild(node);
                }
                SetupDepthsFromParentsAndChildren(root);
                return root;
            }

            internal void RevealTag(int tagId)
            {
                if (_itemIds.TryGetValue(tagId, out int itemId) && _tags.ContainsKey(itemId))
                    SetSelection(new[] { itemId }, TreeViewSelectionOptions.RevealAndFrame);
                else SetSelection(Array.Empty<int>());
            }

            protected override bool CanMultiSelect(TreeViewItem item) => false;
            protected override void SelectionChanged(IList<int> selectedIds)
            {
                _owner._selectedId = selectedIds.Count == 1 && _tags.TryGetValue(selectedIds[0], out Tag tag) ? tag.Id : 0;
                _owner.Repaint();
            }

            protected override void RowGUI(RowGUIArgs args)
            {
                Tag tag = _tags[args.item.id];
                Rect full = args.rowRect;
                _rowRects[tag.Id] = full;

                bool showCount = tag.ChildrenTags.Count > 0;
                bool isShared = _sharedCatalogs.TryGetValue(tag.Id, out string[] sharedWith);

                float rightReserve = 6f;
                if (showCount) rightReserve += 26f;
                if (isShared) rightReserve += 46f;

                Rect content = full;
                CenterRectUsingSingleLineHeight(ref content);
                args.rowRect = new Rect(content.x, content.y, Mathf.Max(0f, content.width - rightReserve), content.height);
                base.RowGUI(args);

                string rowTooltip = tag.FullTagName + "\nID: " + tag.Id;
                if (isShared) rowTooltip += "\nShared with: " + string.Join(", ", sharedWith);
                Rect tooltipRect = args.rowRect;
                tooltipRect.xMin += GetContentIndent(args.item);
                GUI.Label(tooltipRect, new GUIContent("", rowTooltip));

                float cursorRight = full.xMax - 4f;
                if (showCount)
                {
                    Rect countRect = new Rect(cursorRight - 24f, content.y, 24f, content.height);
                    GUI.Label(countRect, new GUIContent(tag.ChildrenTags.Count.ToString(), "Direct child tags"), EditorStyles.centeredGreyMiniLabel);
                    cursorRight -= 26f;
                }
                if (isShared)
                {
                    Rect sharedRect = new Rect(cursorRight - 44f, content.y, 44f, content.height);
                    GUI.Label(sharedRect, new GUIContent("Shared", "Shared with: " + string.Join(", ", sharedWith) + "\nShared branches cannot be renamed in a single catalog."), EditorStyles.centeredGreyMiniLabel);
                }
            }

            protected override void BeforeRowsGUI()
            {
                // Draw only real rows; the rest of the viewport stays quiet and unstriped.
                if (Event.current.type != EventType.Repaint) return;
                GetFirstAndLastVisibleRows(out int first, out int last);
                Color stripe = EditorGUIUtility.isProSkin ? new Color(1, 1, 1, 0.025f) : new Color(0, 0, 0, 0.035f);
                for (int row = first; row <= last; row++)
                    if (row >= 0 && row % 2 == 1) EditorGUI.DrawRect(GetRowRect(row), stripe);
            }

            protected override void ContextClicked()
            {
                var menu = new GenericMenu();
                if (!EditorApplication.isPlayingOrWillChangePlaymode && _owner._source != null)
                    menu.AddItem(new GUIContent("Add Root Tag"), false, () => _owner.QueueInput(null, false, _owner._addButtonRect));
                else
                    menu.AddDisabledItem(new GUIContent("Add Root Tag"));
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("Expand All"), false, ExpandAll);
                menu.AddItem(new GUIContent("Collapse All"), false, CollapseAll);
                menu.ShowAsContext();
                Event.current?.Use();
            }

            protected override void ContextClickedItem(int id)
            {
                if (!_tags.TryGetValue(id, out Tag tag)) return;
                SetSelection(new[] { id }, TreeViewSelectionOptions.FireSelectionChanged);
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("Copy Full Path"), false, () => EditorGUIUtility.systemCopyBuffer = tag.FullTagName);
                menu.AddItem(new GUIContent("Copy ID"), false, () => EditorGUIUtility.systemCopyBuffer = tag.Id.ToString());
                if (!EditorApplication.isPlayingOrWillChangePlaymode && _owner._source != null)
                {
                    menu.AddSeparator("");
                    menu.AddItem(new GUIContent("Add Child Tag"), false, () => _owner.QueueInput(tag, false));
                    if (_sharedCatalogs.ContainsKey(tag.Id))
                        menu.AddDisabledItem(new GUIContent("Rename (Shared branch)"));
                    else
                        menu.AddItem(new GUIContent("Rename"), false, () => _owner.QueueInput(tag, true));
                    menu.AddItem(new GUIContent("Delete Branch"), false, () => _owner.Delete(tag));
                }
                menu.ShowAsContext();
                Event.current?.Use();
            }

            protected override void KeyEvent()
            {
                if (Event.current.type != EventType.KeyDown || !_tags.TryGetValue(GetSelection().FirstOrDefault(), out Tag tag)) return;
                if ((Event.current.control || Event.current.command) && Event.current.keyCode == KeyCode.C)
                {
                    EditorGUIUtility.systemCopyBuffer = tag.FullTagName;
                    Event.current.Use();
                }
                else if (Event.current.keyCode == KeyCode.F2 && !EditorApplication.isPlayingOrWillChangePlaymode && _owner._source != null)
                {
                    _owner.QueueInput(tag, true);
                    Event.current.Use();
                }
                else if (Event.current.keyCode == KeyCode.Delete && !EditorApplication.isPlayingOrWillChangePlaymode && _owner._source != null)
                {
                    _owner.Delete(tag);
                    Event.current.Use();
                }
            }
        }

        private sealed class TagNamePopup : PopupWindowContent
        {
            private readonly string _title;
            private readonly string _prefix;
            private readonly bool _rename;
            private readonly Func<string, string> _submit;
            private string _value;
            private string _error;
            private bool _focus = true;

            internal TagNamePopup(string title, string prefix, string value, bool rename, Func<string, string> submit)
            {
                _title = title;
                _prefix = prefix;
                _value = value;
                _rename = rename;
                _submit = submit;
            }

            private const float Width = 280;
            private float ErrorHeight => string.IsNullOrEmpty(_error) ? 0 : Mathf.Max(36, EditorStyles.helpBox.CalcHeight(new GUIContent(_error), Width - 16));
            public override Vector2 GetWindowSize() => new Vector2(Width, (string.IsNullOrEmpty(_prefix) ? 98 : 120) + (ErrorHeight > 0 ? ErrorHeight + 6 : 0));

            public override void OnGUI(Rect rect)
            {
                // Handle confirmation before the text field consumes Return/Escape.
                if (Event.current.type == EventType.KeyDown && string.IsNullOrEmpty(Input.compositionString))
                {
                    if (Event.current.keyCode == KeyCode.Escape)
                    { Event.current.Use(); editorWindow.Close(); return; }
                    if (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter)
                    { Event.current.Use(); if (!string.IsNullOrWhiteSpace(_value)) Submit(); return; }
                }
                float y = 8;
                GUI.Label(new Rect(8, y, Width - 16, 18), _title, EditorStyles.boldLabel);
                y += 22;
                if (!string.IsNullOrEmpty(_prefix))
                {
                    GUI.Label(new Rect(8, y, Width - 16, 18), new GUIContent("Parent: " + _prefix, _prefix), EditorStyles.miniLabel);
                    y += 22;
                }
                GUI.SetNextControlName("TagName");
                EditorGUI.BeginChangeCheck();
                _value = EditorGUI.TextField(new Rect(8, y, Width - 16, 18), _value);
                if (EditorGUI.EndChangeCheck()) _error = null;
                if (_focus) { EditorGUI.FocusTextInControl("TagName"); _focus = false; }
                y += 20;
                string hint = _rename ? "Renames this segment only; keeps all tag IDs." : "Use '.' for nested tags (e.g. State.Buff.Haste).";
                GUI.Label(new Rect(8, y, Width - 16, 16), hint, EditorStyles.miniLabel);
                y += 20;
                if (ErrorHeight > 0)
                {
                    EditorGUI.HelpBox(new Rect(8, y, Width - 16, ErrorHeight), _error, MessageType.Error);
                    y += ErrorHeight + 6;
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_value)))
                    if (GUI.Button(new Rect(8, y, Width - 16, 20), "Confirm")) Submit();
            }

            private void Submit() { _error = _submit(_value); if (_error == null) editorWindow.Close(); }
        }
    }
}
