namespace Dw3Production.Simulation;

/// <summary>Exclusively reserves additional event slots for a prepared final action.</summary>
/// <remarks>Two extra slots are a deliberate remake improvement over the original 99-slot queue.
/// Only that action's KO, control expiry or BlastStart may use them during commit.</remarks>
internal sealed class BattleFinalQueueReservation
{
    private const int SourceCapacity = 99;
    private object? _owner;
    private bool _committing;

    /// <summary>Counts source-capacity events independently of the extra reserved slots.</summary>
    /// <param name="count">Total occupied slots.</param>
    /// <param name="events">Current physical event slots.</param>
    /// <returns>Events using the original 99 slots.</returns>
    internal static int SourceCount(int count, BattleScheduledEvent?[] events) =>
        count - events.Skip(SourceCapacity).Count(item => item.HasValue);

    /// <summary>Reserves capacity without altering any existing event or generation.</summary>
    /// <param name="events">Physical event slots.</param>
    /// <param name="generations">Physical slot generations.</param>
    /// <returns>Exclusive action token, or null when the reserve is unavailable.</returns>
    internal object? Reserve(ref BattleScheduledEvent?[] events, ref int[] generations)
    {
        if (_owner is not null || events.Skip(SourceCapacity).Any(item => item.HasValue))
        {
            return null;
        }

        if (events.Length < SourceCapacity + 2)
        {
            Array.Resize(ref events, SourceCapacity + 2);
            Array.Resize(ref generations, SourceCapacity + 2);
        }

        return _owner = new object();
    }

    /// <summary>Checks that a token still owns the idle reservation.</summary>
    /// <param name="owner">Token previously granted by this reservation.</param>
    /// <returns>Whether the token remains current and has not entered commit.</returns>
    internal bool Owns(object owner) => ReferenceEquals(_owner, owner) && !_committing;

    /// <summary>Opens the insertion window for the reserving action only.</summary>
    /// <param name="owner">Exclusive action token.</param>
    internal void Begin(object owner)
    {
        if (!ReferenceEquals(_owner, owner) || _committing)
        {
            throw new InvalidOperationException("Final event reservation is no longer available.");
        }

        _committing = true;
    }

    /// <summary>Closes the insertion window and releases the reservation.</summary>
    /// <param name="owner">Exclusive action token.</param>
    internal void End(object owner)
    {
        if (ReferenceEquals(_owner, owner))
        {
            _committing = false;
            _owner = null;
        }
    }

    /// <summary>Closes an insertion window while retaining its owner.</summary>
    /// <param name="owner">Exclusive action token.</param>
    internal void Pause(object owner)
    {
        if (!ReferenceEquals(_owner, owner) || !_committing)
        {
            throw new InvalidOperationException("Final event reservation is no longer active.");
        }

        _committing = false;
    }

    /// <summary>Closes an insertion window, optionally retaining ownership.</summary>
    /// <param name="owner">Exclusive token, if reserved.</param>
    /// <param name="retain">Whether a later phase retains the token.</param>
    internal void Close(object? owner, bool retain)
    {
        if (owner is null)
        {
            return;
        }

        if (retain)
        {
            Pause(owner);
        }
        else
        {
            End(owner);
        }
    }

    /// <summary>Returns the insertion bound for one event during this commit.</summary>
    /// <param name="kind">Candidate event class.</param>
    /// <param name="events">Current event slots.</param>
    /// <returns>Source capacity or a permitted additional slot.</returns>
    internal int Limit(BattleScheduledEventKind kind, BattleScheduledEvent?[] events) =>
        Allows(kind, events) ? SourceCapacity + 2 : SourceCapacity;

    /// <summary>Invalidates the owner when its scheduler is reinitialized.</summary>
    internal void Reset()
    {
        _committing = false;
        _owner = null;
    }

    /// <summary>Checks whether this commit may use an additional physical slot.</summary>
    /// <param name="kind">Candidate event class.</param>
    /// <param name="events">Current event slots.</param>
    /// <returns>Whether the reserved slot is available for this event.</returns>
    internal bool Allows(BattleScheduledEventKind kind, BattleScheduledEvent?[] events) =>
        _committing && kind is BattleScheduledEventKind.KnockOut or BattleScheduledEventKind.BlastStart or BattleScheduledEventKind.PoisonDamage or BattleScheduledEventKind.ParalysisEnd or BattleScheduledEventKind.ConfusionEnd or BattleScheduledEventKind.SleepEnd or BattleScheduledEventKind.AttackBoostEnd
        && events.Skip(SourceCapacity).Any(item => item is null);
}
