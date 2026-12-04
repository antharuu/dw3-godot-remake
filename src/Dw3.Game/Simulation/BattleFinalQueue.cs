namespace Dw3Production.Simulation;

/// <summary>Updates final-encounter turns without changing physical queue order.</summary>
internal static class BattleFinalQueue
{
    /// <summary>Moves the first weakness expiry to one while retaining its physical slot.</summary>
    /// <param name="events">Sparse event slots.</param>
    internal static void ExpediteWeakness(BattleScheduledEvent?[] events)
    {
        for (int index = 0; index < events.Length; index++)
        {
            if (events[index] is { Kind: BattleScheduledEventKind.FinalWeaknessEnd } item)
            {
                events[index] = item with { Delay = 1 };
                return;
            }
        }
    }

    /// <summary>Sets the first existing side turn's delay to zero.</summary>
    /// <param name="events">Sparse event slots.</param>
    /// <param name="side">Side whose pending turn is expedited.</param>
    internal static void Expedite(BattleScheduledEvent?[] events, BattleSide side)
    {
        for (int index = 0; index < events.Length; index++)
        {
            if (events[index] is { } item && item.Kind == BattleTurnSchedulerRules.TurnKind(side))
            {
                events[index] = item with { Delay = 0 };
                return;
            }
        }
    }
}
