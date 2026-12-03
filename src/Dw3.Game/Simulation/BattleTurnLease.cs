namespace Dw3Production.Simulation;

/// <summary>Identifies one physical turn slot as it stood before action resolution.</summary>
/// <param name="Index">Physical scheduler slot.</param>
/// <param name="Generation">Insertion generation of that slot.</param>
/// <param name="Side">Side executing the turn.</param>
/// <param name="FighterSlot">Fighter slot executing the turn.</param>
/// <param name="DueAt">Absolute scheduled time before action-time insertions.</param>
internal readonly record struct BattleTurnLease(int Index, int Generation, BattleSide Side, int FighterSlot, int DueAt)
{
    /// <summary>Creates a lease only for the selected side's turn.</summary>
    /// <param name="item">Selected event.</param>
    /// <param name="index">Physical slot.</param>
    /// <param name="generation">Slot generation.</param>
    /// <param name="side">Executing side.</param>
    /// <param name="fighterSlot">Executing fighter.</param>
    /// <param name="elapsed">Current elapsed time.</param>
    /// <returns>Lease when the selected event is the requested turn.</returns>
    internal static BattleTurnLease? Create(BattleScheduledEvent item, int index, int generation, BattleSide side, int fighterSlot, int elapsed) =>
        item.Kind == BattleTurnSchedulerRules.TurnKind(side) ? new(index, generation, side, fighterSlot, elapsed + item.Delay) : null;

    /// <summary>Rejects a lease whose physical slot no longer holds the captured turn.</summary>
    /// <param name="item">Current slot value.</param>
    /// <param name="generation">Current slot generation.</param>
    internal void RequireCurrent(BattleScheduledEvent? item, int generation)
    {
        if (generation != Generation || item?.Kind != BattleTurnSchedulerRules.TurnKind(Side))
        {
            throw new InvalidOperationException("Captured battle turn was replaced.");
        }
    }
}
