using System;
using UnityEngine;

public enum InputEventType { ButtonPressed = 0, ButtonReleased = 1, DirectionEntered = 2 }
public enum InputStateType { Button = 0, Direction = 1 }

[Serializable]
public struct InputEventClip
{
    public InputEventType type;
    public Enums.InputButton button;
    [Tooltip("Enter a direction, not merely hold it. Neutral means return to center.")]
    public InputDirection direction;

    internal bool IsValid => type == InputEventType.DirectionEntered
        ? direction >= InputDirection.Neutral && direction <= InputDirection.Right
        : (type == InputEventType.ButtonPressed || type == InputEventType.ButtonReleased) && PlayerInputBuffer.IsButton(button);

    internal bool Matches(PlayerInputEvent input, InputDirection entered) => type == InputEventType.DirectionEntered
        ? input.IsMove && direction == entered : !input.IsMove && input.Button == button && (int)input.Kind == (int)type;
}

[Serializable]
public struct PlayerActionInputState
{
    public InputStateType type;
    public Enums.InputButton button;
    public bool held;
    [Min(0f)] public float minimumHoldSeconds;
    public InputDirection direction;

    internal bool IsValid => type == InputStateType.Direction
        ? direction >= InputDirection.Neutral && direction <= InputDirection.Right
        : type == InputStateType.Button && PlayerInputBuffer.IsButton(button)
          && (!held || (!float.IsNaN(minimumHoldSeconds) && !float.IsInfinity(minimumHoldSeconds) && minimumHoldSeconds >= 0f));
}

/// <summary>Inline authored command. Zero steps means no sequence; states describe NOW, not a step in history.</summary>
[Serializable]
public sealed class PlayerActionInput
{
    public InputEventClip[] clips = Array.Empty<InputEventClip>();
    [Range(0f, 2f)] public float maxSequenceTime = 0.5f;
    public PlayerActionInputState[] states = Array.Empty<PlayerActionInputState>();
    public bool IsEmpty => (clips == null || clips.Length == 0) && (states == null || states.Length == 0);

    internal string ConfigurationError()
    {
        if (clips == null || states == null) return "Missing input list.";
        if (clips.Length != 0 && !PlayerActionInputMatcher.ValidSequence(clips, maxSequenceTime)) return "Invalid input sequence.";
        foreach (var clip in clips)
        {
            if (clip.type == InputEventType.DirectionEntered) continue;
            if (clip.button == Enums.InputButton.Defence) return "Defence is not published by the device adapter.";
            if (clip.button == Enums.InputButton.Lock && clip.type == InputEventType.ButtonPressed)
                return "Lock Pressed is reserved for lock selection; Lock Released and current state are available.";
        }
        foreach (var state in states)
        {
            if (!state.IsValid) return "Invalid current input state.";
            if (state.type == InputStateType.Button && state.button == Enums.InputButton.Defence)
                return "Defence is not published by the device adapter.";
        }
        return null;
    }
}
