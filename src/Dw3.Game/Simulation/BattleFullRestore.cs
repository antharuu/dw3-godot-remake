namespace Dw3Production.Simulation;

/// <summary>Applies the qualified revival portion of the European full-restore helper.</summary>
internal static class BattleFullRestore
{
    private static readonly BattleScheduledEventKind[] StatusKinds =
    [
        BattleScheduledEventKind.PoisonDamage,
        BattleScheduledEventKind.ParalysisEnd,
        BattleScheduledEventKind.ConfusionEnd,
        BattleScheduledEventKind.SleepEnd,
        BattleScheduledEventKind.NoSwitchEnd,
        BattleScheduledEventKind.NoDigivolveEnd,
    ];

    /// <summary>Restores each occupied slot without changing MP or status counters.</summary>
    /// <param name="state">Battle owning player slots and events.</param>
    internal static void Apply(BattleState state)
    {
        for (int slot = 0; slot < state.Players.Length; slot++)
        {
            _ = ApplySlot(state, slot);
        }
    }

    /// <summary>Removes at most one event per status bit selected by an item cure.</summary>
    /// <param name="state">Battle owning the event queue.</param>
    /// <param name="slot">Player slot being cured.</param>
    /// <param name="mask">Selected status and restriction bits.</param>
    internal static void RemoveCureEvents(BattleState state, int slot, int mask)
    {
        for (int index = 0; index < StatusKinds.Length; index++)
        {
            if ((mask & (1 << index)) != 0)
            {
                state.RemoveFirstPlayerStatus(StatusKinds[index], slot);
            }
        }
    }

    /// <summary>Restores one occupied slot and reports its presence.</summary>
    /// <param name="state">Battle owning the slot.</param>
    /// <param name="slot">Stable player slot.</param>
    /// <returns>Whether a fighter was present.</returns>
    internal static bool ApplySlot(BattleState state, int slot)
    {
        BattleFighter? fighter = state.Players[slot];
        if (fighter is null || fighter.Id == 0)
        {
            return false;
        }

        foreach (BattleScheduledEventKind kind in StatusKinds)
        {
            state.RemoveFirstPlayerStatus(kind, slot);
        }

        if (fighter.Hp == 0)
        {
            state.RearmEquipmentRecovery(slot);
        }

        fighter.Flags = 0;
        fighter.Hp = fighter.MaxHp;
        return true;
    }
}
