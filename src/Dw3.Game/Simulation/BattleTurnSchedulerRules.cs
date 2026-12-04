namespace Dw3Production.Simulation;

/// <summary>Provides source-qualified selection and opening rules for <see cref="BattleTurnScheduler"/>.</summary>
internal static class BattleTurnSchedulerRules
{
    /// <summary>Attempts an insertion without throwing when the fixed queue is full.</summary>
    /// <param name="count">Occupied event slots.</param>
    /// <param name="capacity">Maximum event slots.</param>
    /// <param name="add">Insertion performed only when room remains.</param>
    internal static void AddIfSpace(int count, int capacity, Action add)
    {
        if (count < capacity)
        {
            add();
        }
    }

    /// <summary>Tests the optional encounter ambush chance after its source level scaling.</summary>
    /// <param name="ambushChance">Raw encounter chance, zero when disabled.</param>
    /// <param name="playerLevel">Current level of the first active partner.</param>
    /// <param name="enemyLevel">Level of the first active enemy.</param>
    /// <param name="rng">Injected shared source.</param>
    /// <returns>Whether the enemy receives the opening turn.</returns>
    internal static bool IsAmbush(int ambushChance, int playerLevel, int enemyLevel, IBattleRng rng)
    {
        if (ambushChance == 0)
        {
            return false;
        }

        int roll = rng.NextValue() % 128;
        if (roll == 0)
        {
            return true;
        }

        int gap = 32 - playerLevel;
        int chance = ambushChance * (gap - enemyLevel) / 32;
        return roll < chance;
    }

    /// <summary>Returns the event kind associated with a turn side.</summary>
    /// <param name="side">Battle side.</param>
    /// <returns>Its ordinary turn kind.</returns>
    internal static BattleScheduledEventKind TurnKind(BattleSide side) =>
        side == BattleSide.Player ? BattleScheduledEventKind.PlayerTurn : BattleScheduledEventKind.EnemyTurn;

    /// <summary>Tests whether a scanned event replaces the current selected event.</summary>
    /// <param name="best">Current selected event.</param>
    /// <param name="candidate">Later scanned event.</param>
    /// <returns>Whether the candidate wins selection.</returns>
    internal static bool ShouldReplaceBest(BattleScheduledEvent best, BattleScheduledEvent candidate) =>
        candidate.Delay < best.Delay || (candidate.Delay == best.Delay && IsTurn(best));

    /// <summary>Tests whether a defense expiry has a reusable or free queue slot.</summary>
    /// <param name="events">Sparse event slots.</param>
    /// <param name="count">Number of occupied slots.</param>
    /// <param name="slot">Stable player slot.</param>
    /// <returns>Whether a refresh or insertion is possible.</returns>
    internal static bool CanScheduleDefenseExpiry(BattleScheduledEvent?[] events, int count, int slot) =>
        count < Math.Min(events.Length, 99) || events.Any(e => e is { Kind: BattleScheduledEventKind.DefenseBoostEnd, Side: BattleSide.Player } item && item.FighterSlot == slot);

    /// <summary>Removes at most the first matching physical status event.</summary>
    /// <param name="events">Sparse scheduler slots.</param>
    /// <param name="kind">Status event kind.</param>
    /// <param name="side">Owning side.</param>
    /// <param name="slot">Stable fighter slot.</param>
    /// <returns>The number of entries removed.</returns>
    internal static int RemoveFirstStatus(BattleScheduledEvent?[] events, BattleScheduledEventKind kind, BattleSide side, int slot)
    {
        for (int index = 0; index < events.Length; index++)
        {
            if (events[index] is { } item && item.Kind == kind && item.Side == side && item.FighterSlot == slot)
            {
                events[index] = null;
                return 1;
            }
        }

        return 0;
    }

    /// <summary>Identifies expiry families whose refresh retains the source queue slot.</summary>
    /// <param name="kind">Scheduled event kind.</param>
    /// <returns>Whether a qualified refresh is in place.</returns>
    internal static bool RefreshesInPlace(BattleScheduledEventKind kind) => kind is
        BattleScheduledEventKind.ParalysisEnd or BattleScheduledEventKind.ConfusionEnd or BattleScheduledEventKind.SleepEnd or
        BattleScheduledEventKind.AttackBoostEnd or BattleScheduledEventKind.DefenseBoostEnd or BattleScheduledEventKind.SpeedBoostEnd;

    /// <summary>Finds a pending item tick, retaining a preferred target when possible.</summary>
    /// <param name="events">Sparse event slots.</param>
    /// <param name="preferred">Preferred target.</param>
    /// <returns>A queued target, or null when none exists.</returns>
    internal static BattleAutoRecovery? PendingItemRecovery(BattleScheduledEvent?[] events, BattleAutoRecovery? preferred)
    {
        BattleAutoRecovery? first = null;
        foreach (BattleScheduledEvent? entry in events)
        {
            if (entry is not { Kind: BattleScheduledEventKind.AutoRecovery, Value: 0xBD } recovery)
            {
                continue;
            }

            var candidate = new BattleAutoRecovery(recovery.Side, recovery.FighterSlot, recovery.Value);
            if (candidate == preferred)
            {
                return candidate;
            }

            first ??= candidate;
        }

        return first;
    }

    /// <summary>Tests whether an event is a player or enemy turn.</summary>
    /// <param name="item">Event to inspect.</param>
    /// <returns>Whether it is an ordinary turn.</returns>
    private static bool IsTurn(BattleScheduledEvent item) => item.Kind is BattleScheduledEventKind.PlayerTurn or BattleScheduledEventKind.EnemyTurn;
}
