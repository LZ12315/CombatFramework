using System.Collections.Generic;

/// <summary>Read-only recognizer for one published input boundary. Never polls devices or starts actions.</summary>
internal static class PlayerActionInputMatcher
{
    internal static bool TryMatch(PlayerActionInput command, PlayerInputBuffer input, PlayerInputDirections directions,
        out PlayerInputMatch match)
    {
        match = default;
        if (input == null || input.Tick == 0 || directions == null || !directions.IsCurrentFor(input)
            || command == null || command.ConfigurationError() != null) return false;
        bool usesDirection = false;
        foreach (var state in command.states)
        {
            if (!MatchesState(state, input, directions)) return false;
            usesDirection |= state.type == InputStateType.Direction;
        }
        PlayerInputEventMatch[] events = null;
        if (command.clips.Length > 0)
        {
            bool hasDirectionClip = System.Array.Exists(command.clips, clip => clip.type == InputEventType.DirectionEntered);
            if (!TrySequence(command.clips, command.maxSequenceTime, input, hasDirectionClip ? directions : null, out events))
                return false;
            usesDirection |= hasDirectionClip;
        }
        match = new PlayerInputMatch(input, events, usesDirection ? directions : null);
        return match.IsCurrentFor(input);
    }

    private static bool MatchesState(PlayerActionInputState state, PlayerInputBuffer input, PlayerInputDirections directions)
    {
        if (input == null || !state.IsValid) return false;
        if (state.type == InputStateType.Direction)
            return directions != null && directions.IsCurrentFor(input) && directions.HasReference && directions.Current == state.direction;
        return state.held ? input.IsHeld(state.button) && input.HeldSeconds(state.button) >= state.minimumHoldSeconds : !input.IsHeld(state.button);
    }

    internal static bool ValidSequence(InputEventClip[] clips, float span)
    {
        if (clips == null || clips.Length == 0 || float.IsNaN(span) || float.IsInfinity(span) || span < 0f || span > PlayerInputBuffer.MaxContextSeconds) return false;
        foreach (var clip in clips) if (!clip.IsValid) return false;
        return true;
    }

    private readonly struct Record
    {
        public readonly PlayerInputEvent Input;
        public readonly InputDirection Direction;
        public Record(PlayerInputEvent input, InputDirection direction = default) { Input = input; Direction = direction; }
    }

    private static bool TrySequence(InputEventClip[] clips, float span, PlayerInputBuffer input,
        PlayerInputDirections directions, out PlayerInputEventMatch[] events)
    {
        events = null;
        // Single button bindings are the common case; the journal already orders eligible terminals.
        if (clips.Length == 1 && clips[0].type != InputEventType.DirectionEntered)
        {
            if (!input.TryFindEvent(clips[0].button, (InputButtonEventKind)clips[0].type, out var edge)) return false;
            events = new[] { edge };
            return true;
        }
        if (directions != null && !directions.HasReference) return false;
        var records = new List<Record>();
        foreach (PlayerInputEvent item in input.Events)
            if (input.IsAvailable(item) && (directions == null || directions.IsInReference(item))) records.Add(new Record(item));
        if (directions != null)
            foreach (PlayerInputDirections.Entry entry in directions.Events)
                if (input.IsAvailable(entry.Source)) records.Add(new Record(entry.Source, entry.Direction));
        records.Sort((a, b) => PlayerInputBuffer.Compare(a.Input.Time, a.Input.Id, b.Input.Time, b.Input.Id));
        for (int end = 0; end < records.Count; end++)
        {
            Record terminal = records[end];
            if (input.Now - terminal.Input.Time > input.BufferSeconds + PlayerInputBuffer.TimeEpsilon
                || !clips[clips.Length - 1].Matches(terminal.Input, terminal.Direction)) continue;
            var selected = new PlayerInputEventMatch[clips.Length];
            double validUntil = terminal.Input.Time + input.BufferSeconds;
            selected[clips.Length - 1] = new PlayerInputEventMatch(input, terminal.Input, validUntil);
            int position = end - 1, step = clips.Length - 2;
            // Latest possible predecessors for the oldest fresh terminal; allow intervening events.
            for (; step >= 0; step--)
            {
                while (position >= 0 && !clips[step].Matches(records[position].Input, records[position].Direction)) position--;
                if (position < 0) break;
                selected[step] = new PlayerInputEventMatch(input, records[position].Input, validUntil);
                position--;
            }
            if (step >= 0 || terminal.Input.Time - selected[0].Input.Time > span + PlayerInputBuffer.TimeEpsilon) continue;
            events = selected;
            return true;
        }
        return false;
    }
}
