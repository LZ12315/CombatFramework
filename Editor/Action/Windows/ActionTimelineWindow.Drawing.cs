#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

// Layout reference: native Timeline's track list, ruler and content-view grouping.
// https://docs.unity3d.com/Packages/com.unity.timeline@1.7/manual/tl_window.html
// Layout grouping: https://www.foundations.unity.com/patterns/content-organization
// USS compatibility: https://docs.unity3d.com/2022.3/Documentation/Manual/UIE-USS-Properties-Reference.html
public sealed partial class ActionTimelineWindow
{
    private const string TimeDisplayPreference = "CombatSample.ActionTimeline.TimeDisplay";
    private const string TrackHeightPreference = "CombatSample.ActionTimeline.TrackHeight";
    // Keep empty track-list space reachable without adding synthetic lanes or grid dividers.
    // Spacing reference: https://www.foundations.unity.com/patterns/content-organization
    private const float TrackBottomPadding = 48f;
    private enum RulerTimeDisplay { Frames, Seconds }
    private enum TrackHeightMode { Compact, Normal, Tall }
    private RulerTimeDisplay _timeDisplay;
    private TrackHeightMode _trackHeightMode;
    private VisualElement _mutedLaneLayer;
    private VisualElement _navigatorPlayhead;
    private Label _playheadCap;
    private GUIStyle _rulerLabelStyle;
    private GUIStyle _framePillStyle;

    private float AnimationLaneHeight => _trackHeightMode == TrackHeightMode.Compact ? 28f :
        _trackHeightMode == TrackHeightMode.Tall ? 48f : ActionEditorTheme.AnimationLaneHeight;
    private float GameplayLaneHeight => _trackHeightMode == TrackHeightMode.Compact ? 24f :
        _trackHeightMode == TrackHeightMode.Tall ? 44f : ActionEditorTheme.GameplayLaneHeight;

    private void LoadVisualPreferences()
    {
        _timeDisplay = (RulerTimeDisplay)Mathf.Clamp(EditorPrefs.GetInt(TimeDisplayPreference, 0), 0, 1);
        _trackHeightMode = (TrackHeightMode)Mathf.Clamp(EditorPrefs.GetInt(TrackHeightPreference, 1), 0, 2);
    }

    private void ShowOptionsMenu()
    {
        if (HasActivePointerGesture) return;
        var menu = new GenericMenu();
        AddTimeDisplayMenuItems(menu);
        menu.AddItem(new GUIContent("Magnetic Snapping"), _snapEnabled, () =>
        {
            _snapEnabled = !_snapEnabled;
            _activeSnap = null;
            if (IsManipulating) UpdateManipulationFromPointer(_lastSnapInverted);
        });
        menu.AddItem(new GUIContent("Fit All"), false, FitAll);
        menu.AddSeparator(string.Empty);
        foreach (TrackHeightMode height in Enum.GetValues(typeof(TrackHeightMode)))
            menu.AddItem(new GUIContent("Track Height/" + height), _trackHeightMode == height, () =>
            {
                if (HasActivePointerGesture) return;
                _trackHeightMode = height;
                EditorPrefs.SetInt(TrackHeightPreference, (int)height);
                RefreshDocumentAndViews();
            });
        menu.ShowAsContext();
    }

    private void AddTimeDisplayMenuItems(GenericMenu menu)
    {
        foreach (RulerTimeDisplay display in Enum.GetValues(typeof(RulerTimeDisplay)))
            menu.AddItem(new GUIContent("Time Display/" + display), _timeDisplay == display, () =>
            {
                if (HasActivePointerGesture) return;
                _timeDisplay = display;
                EditorPrefs.SetInt(TimeDisplayPreference, (int)display);
                _rulerCanvas?.MarkDirtyRepaint();
                RefreshPlayheadCap();
            });
    }

    private string FormatRulerTime(long frame) => _timeDisplay == RulerTimeDisplay.Seconds
        ? ((double)frame / ActionSegment.FrameRate).ToString("0.00", CultureInfo.InvariantCulture) + "s"
        : frame.ToString(CultureInfo.InvariantCulture);

    private static VisualElement Decoration(string className)
    {
        var element = new VisualElement { pickingMode = PickingMode.Ignore };
        element.AddToClassList(className);
        return element;
    }

    private void AddClipDecoration(VisualElement body, VisualElement view, ActionDocumentEntry entry)
    {
        if (!(entry.Source is AnimationSegment)) return;
        var indicators = new IMGUIContainer { pickingMode = PickingMode.Ignore };
        indicators.AddToClassList("action-editor-clip-indicators");
        indicators.onGUIHandler = () => DrawAnimationIndicators(indicators,
            DisplayEntry(view.userData as ActionDocumentEntry ?? entry)?.Source as AnimationSegment);
        body.Add(indicators);
        RefreshClipDecoration(view, entry);
    }

    private static void RefreshClipDecoration(VisualElement view, ActionDocumentEntry entry)
    {
        VisualElement body = view.Q<VisualElement>(className: "action-editor-range-body");
        if (body != null)
        {
            AnimationSegment segment = entry?.Source as AnimationSegment;
            AnimationClip clip = segment?.AnimationAsset != null ? segment.AnimationAsset.Clip : null;
            body.EnableInClassList("action-editor-clip-trim-start", segment != null && segment.SourceStartTime > 0.001f);
            body.EnableInClassList("action-editor-clip-trim-end", clip != null && segment.SourceEndTime < clip.length - 0.001f);
        }
        view.Q<IMGUIContainer>(className: "action-editor-clip-indicators")?.MarkDirtyRepaint();
    }

    private void DrawAnimationIndicators(VisualElement element, AnimationSegment segment)
    {
        if (segment == null || Event.current.type != EventType.Repaint) return;
        float width = element.contentRect.width;
        float height = element.contentRect.height;
        Color ink = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.32f) : new Color(0f, 0f, 0f, 0.30f);
        if (Mathf.Abs(segment.PlayRate - 1f) > 0.001f && width > 12f)
        {
            // Keep the existing 5px vs 15px rate cue. Bound work to the
            // viewport while preserving the dash phase when a long clip is partially visible.
            float dash = segment.PlayRate > 1f ? 5f : 15f;
            float left = Mathf.Max(4f, _contentScroll.contentViewport.worldBound.xMin - element.worldBound.xMin);
            float right = Mathf.Min(width - 4f, _contentScroll.contentViewport.worldBound.xMax - element.worldBound.xMin);
            float first = 4f + Mathf.Floor((left - 4f) / (dash * 2f)) * dash * 2f;
            for (float x = first; x < right; x += dash * 2f)
            {
                float start = Mathf.Max(left, x);
                float end = Mathf.Min(right, x + dash);
                if (end > start) EditorGUI.DrawRect(new Rect(start, 3f, end - start, 1f), ink);
            }
        }
        if (width < 48f) return;
        float y = Mathf.Max(2f, height - 9f);
        if (segment.SourceStartTime > 0.001f) DrawTrimBadge(5f, y, false, ink);
        AnimationClip clip = segment.AnimationAsset != null ? segment.AnimationAsset.Clip : null;
        if (clip != null && segment.SourceEndTime < clip.length - 0.001f)
            DrawTrimBadge(width - 6f, y, true, ink);
    }

    private static void DrawTrimBadge(float x, float y, bool right, Color ink)
    {
        float direction = right ? -1f : 1f;
        EditorGUI.DrawRect(new Rect(x, y, 1f, 7f), ink);
        EditorGUI.DrawRect(new Rect(right ? x - 3f : x, y, 4f, 1f), ink);
        EditorGUI.DrawRect(new Rect(x + direction, y + 2f, 1f, 3f), ink);
    }

    private void DrawTrackSlots()
    {
        float scroll = _contentScroll.scrollOffset.y;
        float bottom = scroll + ResolvedSize(_contentScroll.contentViewport, false);
        for (int index = -1; index < _document.Lanes.Count; index++)
        {
            float y = _geometry.LaneTop(index);
            float height = index < 0 ? AnimationLaneHeight : GameplayLaneHeight;
            if (y + height < scroll || y > bottom) continue;
            ActionDocumentEntry lane = index < 0 ? null : _document.Lanes[index];
            bool selected = lane != null && ((lane.HasStableSelection && ActionEditorContext.Shared.IsSelected(lane.EditorId)) ||
                string.Equals(_transientDisplayKey, lane.DisplayKey, StringComparison.Ordinal));
            EditorGUI.DrawRect(new Rect(0f, y, _geometry.ContentWidth, height - 3f),
                selected ? ActionEditorTheme.TrackSlotSelected : ActionEditorTheme.TrackSlot);
        }
    }

    private void BuildCanvasOverlays()
    {
        _mutedLaneLayer = CreateContentLayer("action-editor-muted-lane-layer", PickingMode.Ignore);
        _contentCanvas.Add(_mutedLaneLayer);
    }

    private void RefreshMutedLaneOverlays()
    {
        if (_mutedLaneLayer == null || _document == null || _geometry == null) return;
        _mutedLaneLayer.Clear();
        foreach (ActionDocumentEntry lane in _document.Lanes)
        {
            if (!DisplayEntry(lane).Muted) continue;
            var overlay = Decoration("action-editor-muted-lane-overlay");
            overlay.style.top = _geometry.LaneTop(lane.LaneIndex);
            overlay.style.height = GameplayLaneHeight - 3f;
            _mutedLaneLayer.Add(overlay);
        }
    }

    private void BuildPlayheadCap()
    {
        _playheadCap = new Label("0") { pickingMode = PickingMode.Ignore };
        _playheadCap.AddToClassList("action-editor-playhead-cap");
        _rulerPlayhead.Add(_playheadCap);
    }

    private void RefreshPlayheadCap()
    {
        if (_playheadCap == null || _geometry == null) return;
        string text = FormatRulerTime(PreviewSnapFrame);
        float width = EstimatePillWidth(text);
        float x = CurrentPlayheadX();
        float left = Mathf.Clamp(x - width * 0.5f, 2f, Mathf.Max(2f, _geometry.ContentWidth - width - 2f));
        _playheadCap.text = text;
        _playheadCap.style.width = width;
        _playheadCap.style.left = Mathf.Round(left - x);
        bool snapped = (_rulerPlayhead != null && _rulerPlayhead.ClassListContains("action-editor-playhead-snapped")) ||
                       (_interaction == InteractionState.Scrub && _scrubSnap.HasValue);
        _playheadCap.EnableInClassList("action-editor-playhead-cap-snapped", snapped);
    }

    // Pure string width estimate so UIElements refresh never calls EditorStyles outside OnGUI.
    private static float EstimatePillWidth(string text)
    {
        int len = string.IsNullOrEmpty(text) ? 1 : text.Length;
        return Mathf.Max(26f, Mathf.Ceil(len * 6.5f + 12f));
    }

    // Opaque, non-overlapping rect strips give a crisp 3px corner for IMGUI ruler range pills.
    private static void DrawRoundedPill(Rect rect, Color color)
    {
        EditorGUI.DrawRect(new Rect(rect.x + 3f, rect.y, rect.width - 6f, 1f), color);
        EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, 2f), color);
        EditorGUI.DrawRect(new Rect(rect.x, rect.y + 3f, rect.width, rect.height - 6f), color);
        EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.yMax - 3f, rect.width - 2f, 2f), color);
        EditorGUI.DrawRect(new Rect(rect.x + 3f, rect.yMax - 1f, rect.width - 6f, 1f), color);
    }

    private void DrawRulerDuration(float height)
    {
        float end = Mathf.Round(_geometry.FrameToPixel(ActionEditorContext.Shared.PreviewDurationFrames, out bool overflow));
        if (overflow) return;
        float shadeLeft = Mathf.Clamp(end, 0f, _geometry.ContentWidth);
        if (_geometry.ContentWidth > shadeLeft)
            EditorGUI.DrawRect(new Rect(shadeLeft, 0f, _geometry.ContentWidth - shadeLeft, height), ActionEditorTheme.PostDurationShade);
        if (end >= 0f && end <= _geometry.ContentWidth)
            EditorGUI.DrawRect(new Rect(end, 0f, 1f, height), ActionEditorTheme.DurationBoundary);
    }

    private void BuildNavigatorIndicators()
    {
        _navigatorPlayhead = Decoration("action-editor-navigator-playhead");
        _timeNavigator.Add(_navigatorPlayhead);
    }

    private void RefreshNavigatorIndicators()
    {
        if (_timeNavigator == null || _navigatorPlayhead == null) return;
        float width = ResolvedSize(_timeNavigator, true);
        if (width <= 1f) return;
        bool captured = _interaction == InteractionState.TimeNavigatorPan ||
                        _interaction == InteractionState.TimeNavigatorResizeLeft || _interaction == InteractionState.TimeNavigatorResizeRight;
        double extent = Math.Max(1d, captured ? _navigatorStartExtent : _timeViewport.NavigatorDomainEndFrame);
        _navigatorPlayhead.style.left = Mathf.Clamp((float)(ActionEditorContext.Shared.PreviewPosition / extent) * width, 0f, width - 1f);
    }
    // Presentation only: document DisplayName remains the stable contract for animation and lanes.
    private static string SemanticEntryTitle(ActionDocumentEntry entry)
    {
        switch (entry?.Source)
        {
            case TagItem item:
                var tag = item.Config?.tag?.GetTag();
                return tag != null ? $"Tag: {tag.TagName}" : "Tag";
            case EffectItem item:
                return item.Config?.prefab != null ? $"Effect: {item.Config.prefab.name}" : "Effect";
            case HitBoxItem item:
                return item.Config?.hitboxConfig != null ? $"HitBox · {item.Config.hitboxConfig.shape}" : "HitBox";
            case RootMotionItem item:
                if (item.Config?.animationAsset == null) return "RootMotion";
                string root = $"RM: {item.Config.animationAsset.name}";
                if (Mathf.Abs(item.Config.playRate - 1f) > 0.01f) root += FormattableString.Invariant($" ×{item.Config.playRate:0.##}");
                if (Mathf.Abs(item.Config.distanceScale - 1f) > 0.01f) root += FormattableString.Invariant($" d×{item.Config.distanceScale:0.##}");
                return root;
            case MotionPolicyItem item:
                var parts = new List<string>();
                MotionPolicyItemConfig config = item.Config;
                if (config != null)
                {
                    if (config.useMovementControl) parts.Add($"Move:{config.movement}");
                    if (config.useLocomotionScale) parts.Add(FormattableString.Invariant($"Loc:{config.locomotionScale:0.##}x"));
                    if (config.useTurnControl) parts.Add($"Turn:{config.turning}");
                    if (config.useAirLocomotionScale) parts.Add(FormattableString.Invariant($"Air:{config.airLocomotionScale:0.##}x"));
                    if (config.useGravityScale) parts.Add(FormattableString.Invariant($"Grav:{config.gravityScale:0.##}x"));
                }
                return parts.Count > 0 ? string.Join(" · ", parts) : "MotionPolicy";
            case MoveToTargetItem item:
                return item.Config != null ? FormattableString.Invariant($"MoveTo ({item.Config.speed:0.#}m/s)") : "MoveTo";
            case ScreenShakeItem item:
                return item.Config != null ? $"Shake · {(item.Config.mode == ActionScreenShakeMode.IndependentAxes ? "Axes" : item.Config.direction.ToString())}" : "Shake";
            case SelfRotationItem item:
                return item.Config != null ? $"Rotate · {item.Config.source}" : "Rotate";
            case VelocityOverrideItem _: return "Velocity";
            case ImpulseItem _: return "Impulse";
            default: return entry?.DisplayName ?? "Null entry";
        }
    }

    // Native Timeline 1.7.7 TimeIndicator: tint the ruler interval and label its boundaries.
    // Keep this feedback above the clips, as in the native Content view / Timeline ruler:
    // https://docs.unity3d.com/Packages/com.unity.timeline@1.7/manual/tl_window.html
    // The playhead owns the scrub readout; drag/trim/drop retain their endpoint frame pills.
    // https://docs.unity3d.com/Packages/com.unity.timeline@1.7/manual/tl_play_cntrls.html
    private void DrawTimeIndicators(bool ruler)
    {
        if (_geometry == null) return;
        if (!TryGetTimeIndicatorRange(out long start, out long end, out bool point)) return;
        float left = _geometry.FrameToPixel(start, out _);
        float right = _geometry.FrameToPixel(end, out _);
        if (!ruler)
        {
            Color guide = new Color(108f / 255f, 146f / 255f, 186f / 255f, 0.40f);
            EditorGUI.DrawRect(new Rect(Mathf.Round(left), 0f, 1f, _geometry.ContentHeight), guide);
            if (!point) EditorGUI.DrawRect(new Rect(Mathf.Round(right), 0f, 1f, _geometry.ContentHeight), guide);
            return;
        }
        if (!point)
        {
            float visibleLeft = Mathf.Clamp(left, 0f, _geometry.ContentWidth);
            float visibleRight = Mathf.Clamp(right, 0f, _geometry.ContentWidth);
            EditorGUI.DrawRect(new Rect(visibleLeft, 0f, Mathf.Max(0f, visibleRight - visibleLeft), ActionEditorTheme.RulerHeight),
                new Color(108f / 255f, 146f / 255f, 186f / 255f, 0.12f));
        }
        // Short clips still need two readable endpoint labels. Pack them to either side.
        float startWidth = FramePillWidth(start);
        float endWidth = FramePillWidth(end);
        float leftPill = Mathf.Clamp(left - startWidth * 0.5f, 0f, Mathf.Max(0f, _geometry.ContentWidth - startWidth));
        float rightPill = Mathf.Clamp(right - endWidth * 0.5f, 0f, Mathf.Max(0f, _geometry.ContentWidth - endWidth));
        if (!point && rightPill < leftPill + startWidth + 3f && left >= 0f && right <= _geometry.ContentWidth)
        {
            float totalWidth = startWidth + endWidth + 3f;
            float firstLeft = Mathf.Clamp((left + right - totalWidth) * 0.5f, 0f, Mathf.Max(0f, _geometry.ContentWidth - totalWidth));
            DrawFramePill(start, firstLeft + startWidth * 0.5f);
            DrawFramePill(end, firstLeft + startWidth + 3f + endWidth * 0.5f);
        }
        else
        {
            DrawFramePill(start, left);
            if (!point) DrawFramePill(end, right);
        }
    }

    private static float FramePillWidth(long frame) => Mathf.Max(24f,
        EditorStyles.miniLabel.CalcSize(new GUIContent(frame.ToString(CultureInfo.InvariantCulture))).x + 12f);

    private void DrawFramePill(long frame, float x)
    {
        if (x < 0f || x > _geometry.ContentWidth) return;
        float width = FramePillWidth(frame);
        float left = Mathf.Round(Mathf.Clamp(x - width * 0.5f, 0f, Mathf.Max(0f, _geometry.ContentWidth - width)));
        var rect = new Rect(left, 3f, width, 16f);
        Color background = EditorGUIUtility.isProSkin
            ? new Color32(54, 54, 58, 255) : new Color32(214, 214, 218, 255);
        DrawRoundedPill(rect, background);
        _framePillStyle ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
        _framePillStyle.normal.textColor = EditorGUIUtility.isProSkin
            ? new Color32(232, 232, 232, 255) : new Color32(32, 32, 32, 255);
        GUI.Label(rect, frame.ToString(CultureInfo.InvariantCulture), _framePillStyle);
    }
}
#endif
