/// <summary>Ephemeral receipt. A player command always has publication identity, even without any edges.</summary>
internal readonly struct PlayerInputMatch
{
    private readonly PlayerInputEventMatch[] _events;
    private readonly PlayerInputDirections _directions;
    private readonly long _directionGeneration;
    private readonly PlayerInputBuffer _publication;
    private readonly long _generation, _tick;

    internal PlayerInputMatch(PlayerInputBuffer publication, PlayerInputEventMatch[] events, PlayerInputDirections directions)
    {
        _events = events;
        _directions = directions;
        _directionGeneration = directions?.Generation ?? 0;
        _publication = publication;
        _generation = publication.Generation;
        _tick = publication.Tick;
    }

    public bool IsCurrentFor(PlayerInputBuffer owner) => owner != null && ReferenceEquals(owner, _publication)
        && owner.Generation == _generation && owner.Tick == _tick
        && (_directions == null || (_directions.IsCurrentFor(owner) && _directions.HasReference && _directions.Generation == _directionGeneration))
        && (_events == null || owner.CanConsume(_events));

    public bool TryConsume(PlayerInputBuffer owner) => IsCurrentFor(owner) && (_events == null || owner.TryConsume(_events));
}
