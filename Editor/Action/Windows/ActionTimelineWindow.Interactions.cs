#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

public sealed partial class ActionTimelineWindow
{
    private ActionDocumentEntry _reorderingLane;
    private VisualElement _draggedLaneHeader;
    private VisualElement _laneInsertionLine;
    private int _laneInsertionSlot;
    private bool _scrubSnapEnabled;
    private ActionTimelineSnapResult? _scrubSnap;
    private VisualElement _animationDropGhost;
    private long _animationDropStart;
    private long _animationDropEnd;

    private void OnRulerContextMenu(PointerDownEvent evt)
    {
        if (evt.button != 1 || _interaction != InteractionState.Idle || _document?.Asset == null) return;
        FocusTimelineCommands();
        int frame = PreviewSnapFrame;
        var menu = new GenericMenu();
        // Native grouping: com.unity.timeline@1.7.7/Editor/Trackhead.cs, PlayheadContextMenu.
        // https://docs.unity3d.com/Packages/com.unity.timeline@1.7/manual/clp_select.html
        menu.AddDisabledItem(new GUIContent($"Playhead: Frame {frame}"));
        AddPlayheadSelectionItem(menu, "Items Ending Before", entry => entry.RawEndFrameExclusive <= frame);
        AddPlayheadSelectionItem(menu, "Items Starting Before", entry => entry.StartFrame < frame);
        AddPlayheadSelectionItem(menu, "Items Starting After", entry => entry.StartFrame >= frame);
        AddPlayheadSelectionItem(menu, "Items Ending After", entry => entry.RawEndFrameExclusive > frame);
        AddPlayheadSelectionItem(menu, "Items Intersecting", entry => entry.StartFrame <= frame && frame < entry.RawEndFrameExclusive);
        menu.AddSeparator(string.Empty);
        menu.AddItem(new GUIContent("Fit All (A)"), false, FitAll);
        menu.AddItem(new GUIContent("Frame Selection (F)"), false, FrameSelectionOrAll);
        menu.AddSeparator(string.Empty);
        AddTimeDisplayMenuItems(menu);
        menu.ShowAsContext();
        evt.StopImmediatePropagation();
    }

    private void AddPlayheadSelectionItem(GenericMenu menu, string label, Func<ActionDocumentEntry, bool> predicate)
    {
        ActionTimelineSource asset = _document.Asset;
        menu.AddItem(new GUIContent("Select/" + label), false, () =>
        {
            if (HasActivePointerGesture || _document?.Asset != asset) return;
            _transientDisplayKey = null;
            _statusNotice = null;
            ActionEditorContext.Shared.SetSelection(_document.ContentEntries
                .Where(entry => entry.HasStableSelection && predicate(entry)), false);
        });
    }

    private void ZoomAtPlayhead(double factor)
    {
        if (_geometry == null || HasActivePointerGesture) return;
        CancelPendingScrollRestore();
        ResetWheelAnchor();
        double anchor = ActionEditorContext.Shared.PreviewPosition;
        double start = _timeViewport.VisibleStartFrame;
        double span = _timeViewport.VisibleSpanFrames;
        double ratio = 0.5d;
        if (anchor >= start && anchor <= _timeViewport.VisibleEndFrame)
            ratio = (anchor - start) / Math.Max(1d, span);
        else
            anchor = start + span * 0.5d;
        _timeViewport.ZoomAround(anchor, ratio, factor);
        CommitTimeViewport();
    }

    private void ToggleMuteSelection()
    {
        if (!CanAuthor(out string message)) { SetStatusNotice(message); return; }
        bool changed = ActionEditorCommands.ToggleMuteSelection(_document.Asset,
            ActionEditorContext.Shared.SelectedIds, out bool muted);
        SetStatusNotice(changed ? (muted ? "Muted selected content." : "Unmuted selected content.") :
            "Select Gameplay Lanes or GameplayItems to toggle mute.");
    }

    private bool TryGetSingleRangeSelection(out ActionDocumentEntry entry, out string message)
    {
        entry = null;
        if (!CanAuthor(out message)) return false;
        IReadOnlyList<string> ids = ActionEditorContext.Shared.SelectedIds;
        if (ids.Count != 1 || !_document.ById.TryGetValue(ids[0], out entry) || !entry.HasStableSelection ||
            (!(entry.Source is RangeGameplayItem) && !(entry.Source is AnimationSegment)))
        {
            message = "Select a single RangeGameplayItem or AnimationSegment.";
            return false;
        }
        if (ActionEditorContext.Shared.PreviewSourceEditorId == entry.EditorId)
        {
            message = "Apply or cancel this item's Details draft before trimming or splitting.";
            return false;
        }
        return true;
    }

    private bool TryBuildPlayheadTrim(bool start, out ActionTimelineOperationSnapshot snapshot,
        out ActionTimelineOperationInput input, out string message)
    {
        snapshot = null;
        input = default;
        if (!TryGetSingleRangeSelection(out ActionDocumentEntry entry, out message)) return false;
        int frame = PreviewSnapFrame;
        if (start ? frame >= entry.RawEndFrameExclusive : frame <= entry.StartFrame)
        {
            message = "Trim must leave a duration greater than zero.";
            return false;
        }
        long delta = (long)frame - (start ? entry.StartFrame : entry.RawEndFrameExclusive);
        if (delta < int.MinValue || delta > int.MaxValue)
        {
            message = "Trim exceeds the supported Frame range.";
            return false;
        }
        ActionTimelineOperationKind kind = entry.Source is AnimationSegment
            ? (start ? ActionTimelineOperationKind.TrimLeft : ActionTimelineOperationKind.TrimRight)
            : (start ? ActionTimelineOperationKind.ResizeLeft : ActionTimelineOperationKind.ResizeRight);
        snapshot = ActionTimelineOperationSnapshot.Capture(_document, kind, new[] { entry.EditorId });
        input = ActionTimelineOperationInput.Delta((int)delta);
        ActionTimelineOperationResult result = snapshot?.Evaluate(input);
        if (result?.State == ActionTimelineOperationState.Allowed) return true;
        message = result?.State == ActionTimelineOperationState.NoChange
            ? "The selected edge is already at the playhead."
            : result?.Message ?? "The trim target is no longer available.";
        return false;
    }

    private void TrimSelectionToPlayhead(bool start)
    {
        if (!TryBuildPlayheadTrim(start, out ActionTimelineOperationSnapshot snapshot,
                out ActionTimelineOperationInput input, out string message))
        {
            SetStatusNotice(message);
            return;
        }
        bool committed = ActionEditorCommands.CommitTimelineOperation(snapshot, input, out message);
        SetStatusNotice(committed ? "Trimmed selected content to the playhead." : message);
    }

    private bool CanSplitSelectionAtPlayhead(out ActionDocumentEntry entry, out string message)
    {
        return TryGetSingleRangeSelection(out entry, out message) &&
               ActionEditorCommands.CanSplitRangeItem(_document.Asset, entry.EditorId, PreviewSnapFrame, out message);
    }

    private void SplitSelectionAtPlayhead()
    {
        if (!CanSplitSelectionAtPlayhead(out ActionDocumentEntry entry, out string message))
        {
            SetStatusNotice(message);
            return;
        }
        bool committed = ActionEditorCommands.SplitRangeItem(_document.Asset, entry.EditorId, PreviewSnapFrame, out message);
        SetStatusNotice(committed ? "Split selected item at the playhead." : message);
        if (committed) RevealPrimarySelection();
    }

    private void AddPlayheadEditMenuItems(GenericMenu menu, bool editable)
    {
        var trimStart = new GUIContent("Trim Start to Playhead (I)");
        var trimEnd = new GUIContent("Trim End to Playhead (O)");
        var split = new GUIContent("Split at Playhead (S)");
        if (editable && TryBuildPlayheadTrim(true, out _, out _, out _))
            menu.AddItem(trimStart, false, () => TrimSelectionToPlayhead(true));
        else menu.AddDisabledItem(trimStart);
        if (editable && TryBuildPlayheadTrim(false, out _, out _, out _))
            menu.AddItem(trimEnd, false, () => TrimSelectionToPlayhead(false));
        else menu.AddDisabledItem(trimEnd);
        if (editable && CanSplitSelectionAtPlayhead(out _, out _))
            menu.AddItem(split, false, SplitSelectionAtPlayhead);
        else menu.AddDisabledItem(split);
    }

    private void OnLaneHeaderContextMenu(PointerDownEvent evt, VisualElement row)
    {
        if (evt.button != 1 || HasActivePointerGesture || !(row.userData is ActionDocumentEntry lane)) return;
        _statusNotice = null;
        _transientDisplayKey = null;
        if (lane.HasStableSelection && !ActionEditorContext.Shared.IsSelected(lane.EditorId))
            ActionEditorContext.Shared.Select(ActionSelectionKind.GameplayLane, lane.EditorId, false, false);
        ShowLaneMenu(lane);
        evt.StopImmediatePropagation();
    }

    private void OnAnimationHeaderPointerDown(PointerDownEvent evt)
    {
        if (evt.button != 1 || HasActivePointerGesture) return;
        FocusTimelineCommands();
        int frame = PreviewSnapFrame;
        var menu = new GenericMenu();
        AddAuthoringMenuItem(menu, "Add Animation Segment…", () => BeginAnimationPicker(frame));
        menu.ShowAsContext();
        evt.StopImmediatePropagation();
    }

    private void OnEmptyHeaderPointerDown(PointerDownEvent evt)
    {
        if (evt.button != 1 || HasActivePointerGesture || _document == null) return;
        float y = _headerContent.WorldToLocal(evt.position).y;
        if (y < AnimationLaneHeight + _document.Lanes.Count * GameplayLaneHeight) return;
        FocusTimelineCommands();
        var menu = new GenericMenu();
        AddAuthoringMenuItem(menu, "Add Gameplay Lane", AddGameplayLane);
        menu.ShowAsContext();
        evt.StopPropagation();
    }

    private void BeginLaneReorder(PointerDownEvent evt, VisualElement row)
    {
        if (evt.button != 0 || !(row.userData is ActionDocumentEntry lane)) return;
        SelectEntry(evt, lane, true);
        if (evt.clickCount != 1 || !(lane.Source is GameplayLane) || !lane.HasStableSelection || !CanAuthor(out _)) return;
        if (!TryBeginPointerGesture(evt, InteractionState.PendingLaneReorder, row)) return;
        _reorderingLane = lane;
        _draggedLaneHeader = row;
        _gestureStart = evt.position;
    }

    private void ContinueLaneReorder(PointerMoveEvent evt)
    {
        if (evt.pointerId != _capturedPointer ||
            (_interaction != InteractionState.PendingLaneReorder && _interaction != InteractionState.LaneReorder)) return;
        UpdateLaneReorder(evt.position);
        evt.StopPropagation();
    }

    private void UpdateLaneReorder(Vector2 position)
    {
        if (_interaction == InteractionState.PendingLaneReorder)
        {
            // Vertical threshold prevents a horizontal nudge from starting a track reorder.
            if (!ActionTimelineInteractionMath.PassedDragThreshold(_gestureStart, new Vector2(_gestureStart.x, position.y))) return;
            if (!ActionEditorInteractionGate.TryAcquire(this)) { CancelInteraction(); return; }
            _interaction = InteractionState.LaneReorder;
            _draggedLaneHeader.style.opacity = 0.45f;
            // Unity's Simple reorder mode uses a blue insertion line, leaving rows stationary.
            // https://www.foundations.unity.com/components/reorderable-list
            _laneInsertionLine = new VisualElement { pickingMode = PickingMode.Ignore };
            _laneInsertionLine.AddToClassList("action-editor-lane-insertion");
            _headerViewport.Add(_laneInsertionLine);
        }
        float y = _headerContent.WorldToLocal(position).y - AnimationLaneHeight;
        _laneInsertionSlot = Mathf.Clamp(Mathf.FloorToInt(y / GameplayLaneHeight + 0.5f), 0, _document.Lanes.Count);
        float slotY = AnimationLaneHeight + _laneInsertionSlot * GameplayLaneHeight;
        float viewportY = _headerViewport.WorldToLocal(_headerContent.LocalToWorld(new Vector2(0f, slotY))).y;
        _laneInsertionLine.style.top = Mathf.Round(viewportY) - 1f;
        _laneInsertionLine.BringToFront();
    }

    private void EndLaneReorder(PointerUpEvent evt)
    {
        if (evt.button != 0 || evt.pointerId != _capturedPointer ||
            (_interaction != InteractionState.PendingLaneReorder && _interaction != InteractionState.LaneReorder)) return;
        if (_interaction == InteractionState.LaneReorder)
            UpdateLaneReorder(evt.position);
        bool commit = _interaction == InteractionState.LaneReorder;
        ActionDocumentEntry lane = _reorderingLane;
        if (lane == null) { evt.StopPropagation(); return; }
        ActionTimelineSource asset = _document.Asset;
        int targetIndex = _laneInsertionSlot > lane.LaneIndex ? _laneInsertionSlot - 1 : _laneInsertionSlot;
        CancelInteraction(); // Release capture and the edit gate before publishing Structure.
        if (commit) ActionEditorCommands.MoveLaneToIndex(asset, lane.EditorId, targetIndex);
        evt.StopPropagation();
    }

    private void ClearLaneReorderFeedback()
    {
        if (_draggedLaneHeader != null) _draggedLaneHeader.style.opacity = StyleKeyword.Null;
        _laneInsertionLine?.RemoveFromHierarchy();
        _laneInsertionLine = null;
        _draggedLaneHeader = null;
        _reorderingLane = null;
    }

    private void UpdateAnimationDropPreview(AnimationAsset animation, int frame, bool valid)
    {
        if (animation == null || animation.Clip == null || _geometry == null || HasActivePointerGesture)
        {
            ClearAnimationDropPreview();
            return;
        }
        var segment = new AnimationSegment();
        segment.EditorSetData(frame, animation, 0f, animation.Clip.length, 1f);
        _animationDropStart = frame;
        _animationDropEnd = (long)frame + Math.Max(1, segment.DerivedDurationFrames);
        if (_animationDropGhost == null)
        {
            _animationDropGhost = new VisualElement { pickingMode = PickingMode.Ignore };
            _animationDropGhost.AddToClassList("action-editor-entry");
            _animationDropGhost.AddToClassList("action-editor-animation-entry");
            _animationDropGhost.AddToClassList("action-editor-range-entry");
            _animationDropGhost.AddToClassList("action-editor-drag-ghost");
            var body = Decoration("action-editor-range-body");
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.AddToClassList("action-editor-entry-label");
            body.Add(label);
            _animationDropGhost.Add(body);
            _ghostLayer.Add(_animationDropGhost);
        }
        float left = _geometry.FrameToPixel(_animationDropStart, out _);
        float right = _geometry.FrameToPixel(_animationDropEnd, out _);
        _animationDropGhost.style.left = left;
        _animationDropGhost.style.top = 3f;
        _animationDropGhost.style.width = Mathf.Max(1f, right - left);
        _animationDropGhost.style.height = AnimationLaneHeight - 6f;
        VisualElement rangeBody = _animationDropGhost.Q<VisualElement>(className: "action-editor-range-body");
        rangeBody.style.left = 0f;
        rangeBody.style.width = Mathf.Max(1f, right - left);
        _animationDropGhost.Q<Label>().text = animation.name;
        _animationDropGhost.EnableInClassList("action-editor-drag-invalid", !valid);
        RepaintTimeIndicators();
    }

    private void ClearAnimationDropPreview()
    {
        if (_animationDropGhost == null) return;
        _animationDropGhost.RemoveFromHierarchy();
        _animationDropGhost = null;
        RepaintTimeIndicators();
    }

    private void RepaintTimeIndicators()
    {
        // Range drag/trim/drop pills paint over the playhead cap; live scrub uses the playhead cap itself.
        if (IsManipulating || _animationDropGhost != null)
            _rulerCanvas?.BringToFront();
        else
            _rulerPlayhead?.BringToFront();
        _rulerCanvas?.MarkDirtyRepaint();
        _gridCanvas?.MarkDirtyRepaint();
    }

    private bool TryGetTimeIndicatorRange(out long start, out long end, out bool point)
    {
        start = end = 0;
        point = false;
        if (_animationDropGhost != null)
        {
            start = _animationDropStart;
            end = _animationDropEnd;
            return true;
        }
        if (!IsManipulating || _manipulationEntries.Count == 0) return false;
        ManipulationEntry primary = _manipulationEntries.FirstOrDefault(item =>
            ReferenceEquals(item.Entry.Source, _manipulationPrimary?.Source)) ?? _manipulationEntries[0];
        ActionTimelineOperationCandidate candidate = _operationResult?.ForSource(primary.Entry.Source);
        start = candidate?.StartFrame ?? primary.StartFrame;
        long duration = candidate?.DurationFrames ?? Math.Max(1, primary.DurationFrames);
        if (candidate == null)
        {
            if (_interaction == InteractionState.Move) start += _previewFrameDelta;
            else if (_interaction == InteractionState.ResizeLeft || _interaction == InteractionState.TrimLeft)
            {
                start += _previewFrameDelta;
                duration = Math.Max(1, duration - _previewFrameDelta);
            }
            else duration = Math.Max(1, duration + _previewFrameDelta);
        }
        point = primary.Entry.Source is PointGameplayItem;
        end = point ? start : start + duration;
        return true;
    }

}
#endif
