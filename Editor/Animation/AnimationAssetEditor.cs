#if UNITY_EDITOR
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

[CustomEditor(typeof(AnimationAsset))]
public sealed class AnimationAssetEditor : Editor
{
    // Unity initializes the preview range from AnimationClipEditor.OnInspectorGUI, which
    // isn't drawn in this inspector. Its preview-only API has no public range setter.
    private static readonly System.Type NativeClipEditorType = typeof(Editor).Assembly.GetType("UnityEditor.AnimationClipEditor");
    private static readonly FieldInfo AvatarPreviewField = NativeClipEditorType?.GetField("m_AvatarPreview", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo TimeControlField = AvatarPreviewField?.FieldType.GetField("timeControl", BindingFlags.Instance | BindingFlags.Public);
    private static readonly FieldInfo PreviewStartField = TimeControlField?.FieldType.GetField("startTime", BindingFlags.Instance | BindingFlags.Public);
    private static readonly FieldInfo PreviewStopField = TimeControlField?.FieldType.GetField("stopTime", BindingFlags.Instance | BindingFlags.Public);

    // AvatarPreview has no per-editor model setter. Its constructor reads this shared selection.
    private static readonly System.Type PreviewSelectionType = typeof(Editor).Assembly.GetType("UnityEditor.AvatarPreviewSelection");
    private static readonly MethodInfo GetPreviewSelection = PreviewSelectionType?.GetMethod("GetPreview", BindingFlags.Static | BindingFlags.Public);
    private static readonly MethodInfo SetPreviewSelection = PreviewSelectionType?.GetMethod("SetPreview", BindingFlags.Static | BindingFlags.Public);

    private Editor _clipEditor;
    private AnimationClip _previewClip;
    private GameObject _previewModel;
    private VisualElement _rootMotionCard;
    private AnimationAsset _settingsAsset;
    private AnimationClip _settingsClip;
    private string _settingsPath;
    private Hash128 _settingsHash;
    private ClipSettingsDraft _settingsBaseline;
    private ClipSettingsDraft _settingsDraft;
    private bool _clipSettingsExpanded = true;
    private string _clipSettingsError;
    private bool _cachedEditable;
    private string _cachedDiagnostic;
    private bool _sourceCacheDirty = true;
    private bool HasClipSettingsChanges => !_settingsDraft.Equals(_settingsBaseline);

    private enum RotationBasis { Original, BodyOrientation }
    private enum PositionYBasis { Original, [InspectorName("Center of Mass")] CenterOfMass, Feet }
    private enum PositionXZBasis { Original, [InspectorName("Center of Mass")] CenterOfMass }

    // Value-only draft: drawing this inspector never mutates the clip or importer.
    private struct ClipSettingsDraft
    {
        public bool LoopTime, LoopPose;
        public float CycleOffset;
        public bool BakeRotation;
        public RotationBasis RotationBasedUpon;
        public float RotationOffset;
        public bool BakePositionY;
        public PositionYBasis PositionYBasedUpon;
        public float PositionYOffset;
        public bool BakePositionXZ;
        public PositionXZBasis PositionXZBasedUpon;

        public static ClipSettingsDraft Read(ModelImporterClipAnimation c) => new ClipSettingsDraft
        {
            LoopTime = c.loopTime, LoopPose = c.loopPose, CycleOffset = c.cycleOffset,
            BakeRotation = c.lockRootRotation,
            RotationBasedUpon = c.keepOriginalOrientation ? RotationBasis.Original : RotationBasis.BodyOrientation,
            RotationOffset = c.rotationOffset,
            BakePositionY = c.lockRootHeightY,
            PositionYBasedUpon = c.keepOriginalPositionY ? PositionYBasis.Original
                : c.heightFromFeet ? PositionYBasis.Feet : PositionYBasis.CenterOfMass,
            PositionYOffset = c.heightOffset,
            BakePositionXZ = c.lockRootPositionXZ,
            PositionXZBasedUpon = c.keepOriginalPositionXZ ? PositionXZBasis.Original : PositionXZBasis.CenterOfMass,
        };

        public static ClipSettingsDraft Read(AnimationClipSettings s) => new ClipSettingsDraft
        {
            // Unity 2022.3 names the standalone clip's Loop Pose field loopBlend.
            LoopTime = s.loopTime, LoopPose = s.loopBlend, CycleOffset = s.cycleOffset,
            BakeRotation = s.loopBlendOrientation,
            RotationBasedUpon = s.keepOriginalOrientation ? RotationBasis.Original : RotationBasis.BodyOrientation,
            RotationOffset = s.orientationOffsetY,
            BakePositionY = s.loopBlendPositionY,
            PositionYBasedUpon = s.keepOriginalPositionY ? PositionYBasis.Original
                : s.heightFromFeet ? PositionYBasis.Feet : PositionYBasis.CenterOfMass,
            PositionYOffset = s.level,
            BakePositionXZ = s.loopBlendPositionXZ,
            PositionXZBasedUpon = s.keepOriginalPositionXZ ? PositionXZBasis.Original : PositionXZBasis.CenterOfMass,
        };

        public void Write(ModelImporterClipAnimation c)
        {
            c.loopTime = LoopTime;
            c.loopPose = LoopPose;
            c.cycleOffset = CycleOffset;
            c.lockRootRotation = BakeRotation;
            c.keepOriginalOrientation = RotationBasedUpon == RotationBasis.Original;
            c.rotationOffset = RotationOffset;
            c.lockRootHeightY = BakePositionY;
            c.keepOriginalPositionY = PositionYBasedUpon == PositionYBasis.Original;
            c.heightFromFeet = PositionYBasedUpon == PositionYBasis.Feet;
            c.heightOffset = PositionYOffset;
            c.lockRootPositionXZ = BakePositionXZ;
            c.keepOriginalPositionXZ = PositionXZBasedUpon == PositionXZBasis.Original;
        }

        public void Write(AnimationClipSettings s)
        {
            s.loopTime = LoopTime;
            s.loopBlend = LoopPose;
            s.cycleOffset = CycleOffset;
            s.loopBlendOrientation = BakeRotation;
            s.keepOriginalOrientation = RotationBasedUpon == RotationBasis.Original;
            s.orientationOffsetY = RotationOffset;
            s.loopBlendPositionY = BakePositionY;
            s.keepOriginalPositionY = PositionYBasedUpon == PositionYBasis.Original;
            s.heightFromFeet = PositionYBasedUpon == PositionYBasis.Feet;
            s.level = PositionYOffset;
            s.loopBlendPositionXZ = BakePositionXZ;
            s.keepOriginalPositionXZ = PositionXZBasedUpon == PositionXZBasis.Original;
        }
    }

    private Editor ClipEditor
    {
        get
        {
            var asset = (AnimationAsset)target;
            var clip = asset.Clip;
            var rig = asset.AnimationRigAsset;
            var model = rig != null ? rig.DefaultPreviewPrefab : null;
            if (_previewClip != clip || _previewModel != model)
            {
                if (_clipEditor != null) DestroyImmediate(_clipEditor);
                _previewClip = clip;
                _previewModel = model;
                _clipEditor = clip != null && NativeClipEditorType != null ? CreateEditor(clip, NativeClipEditorType) : null;
            }
            return _clipEditor;
        }
    }
    private void OnDisable()
    {
        Undo.undoRedoPerformed -= OnClipSettingsUndoRedo;
        EditorApplication.projectChanged -= OnProjectChanged;
        InvalidateClipPreview();
        ResetClipSettings();
        _rootMotionCard = null;
    }

    private void InvalidateClipPreview()
    {
        if (_clipEditor != null) DestroyImmediate(_clipEditor);
        _clipEditor = null;
        _previewClip = null;
        _previewModel = null;
    }

    private void OnClipSettingsUndoRedo()
    {
        _sourceCacheDirty = true;
        InvalidateClipPreview();
        Repaint();
    }

    private void OnProjectChanged()
    {
        _sourceCacheDirty = true;
        Repaint();
    }

    private void ResetClipSettings()
    {
        _settingsAsset = null;
        _settingsClip = null;
        _settingsPath = null;
        _settingsHash = default;
        _settingsBaseline = default;
        _settingsDraft = default;
        _clipSettingsError = null;
        _cachedEditable = false;
        _cachedDiagnostic = null;
        _sourceCacheDirty = true;
    }
    public override bool HasPreviewGUI()
    {
        var editor = ClipEditor;
        if (editor == null) return false;
        if (_previewModel == null || GetPreviewSelection == null || SetPreviewSelection == null
            || AvatarPreviewField?.GetValue(editor) != null)
            return editor.HasPreviewGUI() && SetPreviewRange();

        // Apply the rig default only while this preview initializes. Restore Unity's shared
        // selection afterwards, and leave an initialized preview alone so manual overrides work.
        var type = _previewClip.legacy ? ModelImporterAnimationType.Legacy
            : _previewClip.humanMotion ? ModelImporterAnimationType.Human : ModelImporterAnimationType.Generic;
        object previous = GetPreviewSelection.Invoke(null, new object[] { type });
        try
        {
            SetPreviewSelection.Invoke(null, new object[] { type, _previewModel });
            return editor.HasPreviewGUI() && SetPreviewRange();
        }
        finally
        {
            SetPreviewSelection.Invoke(null, new object[] { type, previous });
        }
    }
    public override void OnInteractivePreviewGUI(Rect rect, GUIStyle background)
    {
        if (HasPreviewGUI()) _clipEditor.OnInteractivePreviewGUI(rect, background);
    }
    public override void OnPreviewGUI(Rect rect, GUIStyle background)
    {
        if (HasPreviewGUI()) _clipEditor.OnPreviewGUI(rect, background);
    }
    public override void OnPreviewSettings()
    {
        if (HasPreviewGUI()) _clipEditor.OnPreviewSettings();
    }

    private bool SetPreviewRange()
    {
        if (_clipEditor == null || PreviewStartField == null || PreviewStopField == null) return false;
        object preview = AvatarPreviewField.GetValue(_clipEditor);
        object timeControl = preview != null ? TimeControlField.GetValue(preview) : null;
        if (timeControl == null) return false;
        var settings = AnimationUtility.GetAnimationClipSettings(_previewClip);
        PreviewStartField.SetValue(timeControl, settings.startTime);
        PreviewStopField.SetValue(timeControl, settings.stopTime);
        return true;
    }

    public override VisualElement CreateInspectorGUI()
    {
        var root = new VisualElement();
        ActionEditorTheme.Apply(root, "action-editor-asset-inspector");
        Undo.undoRedoPerformed -= OnClipSettingsUndoRedo;
        Undo.undoRedoPerformed += OnClipSettingsUndoRedo;
        EditorApplication.projectChanged -= OnProjectChanged;
        EditorApplication.projectChanged += OnProjectChanged;

        AddCard(root, "Animation", DrawAnimation);
        AddCard(root, "Bake", DrawBake);
        _rootMotionCard = AddCard(root, "Root Motion", DrawRootMotion);
        UpdateCardVisibility((AnimationAsset)target);
        return root;
    }

    private VisualElement AddCard(VisualElement root, string title, System.Action<AnimationAsset> draw)
    {
        var card = new VisualElement();
        card.AddToClassList("action-editor-section");
        var heading = new Label(title);
        heading.AddToClassList("action-editor-section-title");
        heading.AddToClassList("action-editor-card-title");
        card.Add(heading);
        card.Add(new IMGUIContainer(() => DrawCard(draw)));
        root.Add(card);
        return card;
    }

    private void DrawCard(System.Action<AnimationAsset> draw)
    {
        var asset = (AnimationAsset)target;
        if (asset == null) return;
        serializedObject.UpdateIfRequiredOrScript();
        draw(asset);
        serializedObject.ApplyModifiedProperties();
        UpdateCardVisibility(asset);
    }

    private void UpdateCardVisibility(AnimationAsset asset)
    {
        bool hasClip = asset != null && asset.Clip != null;
        if (_rootMotionCard != null)
            _rootMotionCard.style.display = hasClip && asset.RootMotionData != null ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private void DrawAnimation(AnimationAsset asset)
    {
        EditorGUILayout.PropertyField(serializedObject.FindProperty("_clip"));
        serializedObject.ApplyModifiedProperties();
        if (asset.Clip == null)
        {
            ResetClipSettings();
            return;
        }
        string path = AssetDatabase.GetAssetPath(asset.Clip);
        EditorGUILayout.LabelField(new GUIContent("Source File"),
            new GUIContent(string.IsNullOrEmpty(path) ? "—" : Path.GetFileName(path), path));
        DrawClipSettings(asset, path);
    }

    private void DrawClipSettings(AnimationAsset asset, string path)
    {
        RefreshClipSettings(asset, path);

        // Native clip-property grouping, without an additional card or custom styling:
        // https://docs.unity3d.com/cn/2022.3/Manual/class-AnimationClip.html
        EditorGUILayout.Space();
        _clipSettingsExpanded = EditorGUILayout.Foldout(_clipSettingsExpanded, "Clip Settings", true);
        if (!_clipSettingsExpanded) return;

        using (new EditorGUI.IndentLevelScope())
        {
            if (!string.IsNullOrEmpty(_cachedDiagnostic))
                EditorGUILayout.HelpBox(_cachedDiagnostic, MessageType.Warning);
            if (!string.IsNullOrEmpty(_clipSettingsError))
                EditorGUILayout.HelpBox(_clipSettingsError, MessageType.Error);

            using (new EditorGUI.DisabledScope(!_cachedEditable))
            {
                EditorGUILayout.LabelField("Loop", EditorStyles.boldLabel);
                _settingsDraft.LoopTime = EditorGUILayout.Toggle("Loop Time", _settingsDraft.LoopTime);
                using (new EditorGUI.DisabledScope(!_settingsDraft.LoopTime))
                {
                    _settingsDraft.LoopPose = EditorGUILayout.Toggle("Loop Pose", _settingsDraft.LoopPose);
                    _settingsDraft.CycleOffset = EditorGUILayout.FloatField("Cycle Offset", _settingsDraft.CycleOffset);
                }

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Root Transform Rotation", EditorStyles.boldLabel);
                _settingsDraft.BakeRotation = EditorGUILayout.Toggle("Bake Into Pose", _settingsDraft.BakeRotation);
                _settingsDraft.RotationBasedUpon = (RotationBasis)EditorGUILayout.EnumPopup("Based Upon", _settingsDraft.RotationBasedUpon);
                _settingsDraft.RotationOffset = EditorGUILayout.FloatField("Offset", _settingsDraft.RotationOffset);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Root Transform Position (Y)", EditorStyles.boldLabel);
                _settingsDraft.BakePositionY = EditorGUILayout.Toggle("Bake Into Pose", _settingsDraft.BakePositionY);
                _settingsDraft.PositionYBasedUpon = (PositionYBasis)EditorGUILayout.EnumPopup("Based Upon (at Start)", _settingsDraft.PositionYBasedUpon);
                _settingsDraft.PositionYOffset = EditorGUILayout.FloatField("Offset", _settingsDraft.PositionYOffset);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Root Transform Position (XZ)", EditorStyles.boldLabel);
                _settingsDraft.BakePositionXZ = EditorGUILayout.Toggle("Bake Into Pose", _settingsDraft.BakePositionXZ);
                _settingsDraft.PositionXZBasedUpon = (PositionXZBasis)EditorGUILayout.EnumPopup("Based Upon", _settingsDraft.PositionXZBasedUpon);
            }

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            using (new EditorGUI.DisabledScope(!_cachedEditable || !HasClipSettingsChanges))
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Revert", GUILayout.Width(64f)))
                    ReloadClipSettings(asset);
                if (GUILayout.Button("Apply", GUILayout.Width(64f)))
                    ApplyClipSettings(asset);
            }
        }
    }

    private void RefreshClipSettings(AnimationAsset asset, string path, bool force = false)
    {
        bool changedSource = _settingsAsset != asset || _settingsClip != asset.Clip || _settingsPath != path;
        if (!_sourceCacheDirty && !changedSource && !force) return;

        // Native importer arrays, file permissions and dependency hashes are queried only on invalidation.
        _cachedEditable = TryGetClipSettingsSource(asset.Clip, path, out var importer, out var clips,
            out int index, out _cachedDiagnostic);
        Hash128 hash = string.IsNullOrEmpty(path) ? default : AssetDatabase.GetAssetDependencyHash(path);
        bool changedHash = _settingsHash != hash;
        if (changedSource || changedHash)
            InvalidateClipPreview();

        // Read fresh settings even if the on-disk hash is unchanged (e.g. an unsaved Undo).
        // External reimports must not discard a local draft. Revert explicitly bypasses this guard.
        if (force || changedSource || !HasClipSettingsChanges)
        {
            _settingsBaseline = importer != null && index >= 0
                ? ClipSettingsDraft.Read(clips[index])
                : ClipSettingsDraft.Read(AnimationUtility.GetAnimationClipSettings(asset.Clip));
            _settingsDraft = _settingsBaseline;
            if (force || changedSource || changedHash)
                _clipSettingsError = null;
        }
        _settingsAsset = asset;
        _settingsClip = asset.Clip;
        _settingsPath = path;
        _settingsHash = hash;
        _sourceCacheDirty = false;
    }

    private void ReloadClipSettings(AnimationAsset asset)
    {
        _sourceCacheDirty = true;
        string path = AssetDatabase.GetAssetPath(asset.Clip);
        RefreshClipSettings(asset, path, true);
        InvalidateClipPreview();
        Repaint();
    }

    private static bool TryGetClipSettingsSource(AnimationClip clip, string path, out ModelImporter importer,
        out ModelImporterClipAnimation[] clips, out int index, out string diagnostic)
    {
        importer = null;
        clips = null;
        index = -1;
        diagnostic = null;
        if (!EditorUtility.IsPersistent(clip) || string.IsNullOrEmpty(path))
        {
            diagnostic = "Clip settings require a saved AnimationClip asset.";
            return false;
        }

        importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer != null)
        {
            clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0)
                clips = importer.defaultClipAnimations;
            int matches = 0;
            for (int i = 0; clips != null && i < clips.Length; i++)
            {
                if (clips[i] == null || clips[i].name != clip.name) continue;
                index = i;
                matches++;
            }
            if (matches != 1)
            {
                index = -1;
                diagnostic = matches == 0
                    ? $"No importer clip named '{clip.name}' was found. Clip settings are disabled."
                    : $"Multiple importer clips are named '{clip.name}'. Clip settings are disabled to avoid editing the wrong clip.";
                return false;
            }
        }
        else if (!AssetDatabase.IsMainAsset(clip)
            || !string.Equals(Path.GetExtension(path), ".anim", System.StringComparison.OrdinalIgnoreCase))
        {
            diagnostic = "Only ModelImporter clips and standalone .anim assets support editing here.";
            return false;
        }

        if (!path.StartsWith("Assets/", System.StringComparison.Ordinal))
        {
            diagnostic = "Clip settings are read-only outside Assets/ (including Packages/).";
            return false;
        }

        // Model settings live in the .meta file. Check both it and the source, including VCS locks.
        return IsClipSettingsFileWritable(path, out diagnostic)
            && IsClipSettingsFileWritable(path + ".meta", out diagnostic);
    }

    private static bool IsClipSettingsFileWritable(string path, out string diagnostic)
    {
        diagnostic = null;
        try
        {
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
            {
                diagnostic = $"Clip settings are disabled: '{path}' is missing or read-only.";
                return false;
            }
            if (!AssetDatabase.IsOpenForEdit(path, out string reason, StatusQueryOptions.UseCachedIfPossible))
            {
                diagnostic = $"Clip settings are disabled: '{path}' is not open for edit. {reason}";
                return false;
            }
            return true;
        }
        catch (System.Exception exception) when (exception is IOException || exception is System.UnauthorizedAccessException)
        {
            diagnostic = $"Cannot access clip source: {exception.Message}";
            return false;
        }
    }

    private void ApplyClipSettings(AnimationAsset asset)
    {
        _sourceCacheDirty = true;
        var clip = asset.Clip;
        string path = AssetDatabase.GetAssetPath(clip);
        try
        {
            // Re-resolve at commit time so external imports cannot leave a stale index or sibling array.
            if (!TryGetClipSettingsSource(clip, path, out var importer, out var clips, out int index, out string diagnostic))
            {
                _clipSettingsError = diagnostic;
                return;
            }
            if (importer != null)
            {
                // Retain every sibling and every unrelated field when promoting default clips to explicit clips.
                var updatedClips = (ModelImporterClipAnimation[])clips.Clone();
                _settingsDraft.Write(updatedClips[index]);
                importer.clipAnimations = updatedClips;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
            }
            else
            {
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                Undo.RecordObject(clip, $"Apply Clip Settings '{clip.name}'");
                _settingsDraft.Write(settings);
                AnimationUtility.SetAnimationClipSettings(clip, settings);
                EditorUtility.SetDirty(clip);
                AssetDatabase.SaveAssetIfDirty(clip);
            }
            // Saving changes the existing bake dependency hash; rebuilding remains a separate user action.
            ReloadClipSettings(asset);
        }
        catch (System.Exception exception) when (!(exception is ExitGUIException))
        {
            _clipSettingsError = $"Could not apply clip settings: {exception.Message}";
            InvalidateClipPreview();
        }
        Repaint();
    }

    private void DrawBake(AnimationAsset asset)
    {
        var rig = serializedObject.FindProperty("_animationRigAsset");
        // Draw the same reference field without the old standalone bake-context header.
        EditorGUI.ObjectField(EditorGUILayout.GetControlRect(), rig, new GUIContent(rig.displayName, rig.tooltip));
        serializedObject.ApplyModifiedProperties();
        AnimationAssetBakeStatus status = AnimationAssetBakeWorkflow.GetStatus(asset);
        if (status.Code == AnimationAssetBakeStatusCode.Ready)
            EditorGUILayout.LabelField(new GUIContent("Status"),
                new GUIContent($"Ready · {asset.RootMotionData.SampleCount} samples", status.Message));
        else
            EditorGUILayout.HelpBox(status.Message, ToMessageType(status.Code));

        using (new EditorGUI.DisabledScope(asset.Clip == null))
        {
            string label = status.Code == AnimationAssetBakeStatusCode.Missing ? "Bake Animation Data" : "Rebuild Animation Data";
            if (GUILayout.Button(label))
            {
                if (!AnimationAssetBakeWorkflow.TryBake(asset, out AnimationAssetBakeOperationResult result))
                    Debug.LogError($"[AnimationAsset Bake] {result.Message}", asset);
                else
                    Debug.Log($"[AnimationAsset Bake] {result.Message}", asset);
            }
        }
    }

    private static void DrawRootMotion(AnimationAsset asset)
    {
        var trajectory = asset.RootMotionData;
        if (asset.Clip == null || trajectory == null) return;
        DrawCurve("Root X", trajectory.SampleTimes, trajectory.CumulativePositions, 0);
        DrawCurve("Root Y", trajectory.SampleTimes, trajectory.CumulativePositions, 1);
        DrawCurve("Root Z", trajectory.SampleTimes, trajectory.CumulativePositions, 2);
    }

    private static void DrawCurve(string label, System.Collections.Generic.IReadOnlyList<float> times,
        System.Collections.Generic.IReadOnlyList<Vector3> positions, int axis)
    {
        int count = Mathf.Min(times.Count, positions.Count);
        var keys = new Keyframe[count];
        for (int i = 0; i < count; i++) keys[i] = new Keyframe(times[i], positions[i][axis]);
        EditorGUILayout.CurveField(label, LinearCurve(keys), GUILayout.Height(50));
    }

    private static AnimationCurve LinearCurve(Keyframe[] keys)
    {
        var curve = new AnimationCurve(keys);
        for (int i = 0; i < keys.Length; i++)
        {
            AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
        }
        return curve;
    }

    private static MessageType ToMessageType(AnimationAssetBakeStatusCode code)
    {
        return code switch
        {
            AnimationAssetBakeStatusCode.Ready => MessageType.Info,
            AnimationAssetBakeStatusCode.Missing => MessageType.Warning,
            _ => MessageType.Error,
        };
    }
}
#endif
