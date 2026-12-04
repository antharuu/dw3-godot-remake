namespace Dw3Production.Simulation;

/// <summary>Detached exact event-queue state used to reject stale prepared actions.</summary>
/// <param name="Events">Events in physical slot order.</param>
/// <param name="Generations">Slot generations in physical order.</param>
/// <param name="Elapsed">Elapsed battle time.</param>
/// <param name="Count">Number of occupied slots.</param>
internal sealed record BattleQueueStamp(BattleScheduledEvent?[] Events, int[] Generations, int Elapsed, int Count)
{
    /// <summary>Recognizes exactly one removed slot, with no elapsed time or other changes.</summary>
    /// <param name="current">Current detached queue state.</param>
    /// <returns>Whether precisely one occupied slot disappeared.</returns>
    internal bool IsSingleRemoval(BattleQueueStamp current)
    {
        if (current.Count != Count - 1 || current.Elapsed != Elapsed
            || !Generations.SequenceEqual(current.Generations) || Events.Length != current.Events.Length)
        {
            return false;
        }

        int removed = 0;
        for (int index = 0; index < Events.Length; index++)
        {
            if (Events[index] == current.Events[index])
            {
                continue;
            }

            if (Events[index] is null || current.Events[index] is not null || ++removed > 1)
            {
                return false;
            }
        }

        return removed == 1;
    }

    /// <summary>Compares every physical slot and generation with the current queue.</summary>
    /// <param name="events">Current event slots.</param>
    /// <param name="generations">Current slot generations.</param>
    /// <param name="elapsed">Current elapsed battle time.</param>
    /// <param name="count">Current occupied slot count.</param>
    /// <returns>Whether the queue is unchanged.</returns>
    internal bool Matches(BattleScheduledEvent?[] events, int[] generations, int elapsed, int count) =>
        Count == count && Elapsed == elapsed && MatchesPrefix(events, generations);

    /// <summary>Ignores an unused extra reservation slot without ignoring any occupied event.</summary>
    /// <param name="events">Current physical slots.</param>
    /// <param name="generations">Current physical generations.</param>
    /// <returns>Whether every captured slot and any appended empty slot match.</returns>
    private bool MatchesPrefix(BattleScheduledEvent?[] events, int[] generations) =>
        Events.Length <= events.Length && Generations.Length <= generations.Length
        && Events.SequenceEqual(events.Take(Events.Length)) && Generations.SequenceEqual(generations.Take(Generations.Length))
        && events.Skip(Events.Length).All(item => item is null) && generations.Skip(Generations.Length).All(value => value == 0);
}
