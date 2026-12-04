namespace Dw3Production.Simulation;

/// <summary>Owns the bounded relative-time battle event queue and EU equal-time selection rule.</summary>
public sealed class BattleTurnScheduler
{
    private const int Capacity = 99;
    private readonly BattleFinalQueueReservation _finalReservation = new();
    private BattleScheduledEvent?[] _events = new BattleScheduledEvent?[Capacity];
    private int[] _generations = new int[Capacity];

    /// <summary>Gets elapsed battle-time units removed from popped events.</summary>
    public int Elapsed { get; private set; }

    /// <summary>Gets the number of pending events.</summary>
    public int Count { get; private set; }

    /// <summary>Gets the delay until the next selected event is due without consuming it.</summary>
    public int NextDueDelay => EventAt(FindNextIndex()).Delay;

    /// <summary>Gets the kind of the next queued event without consuming it.</summary>
    public BattleScheduledEventKind NextKind => EventAt(FindNextIndex()).Kind;

    /// <summary>Gets a value indicating whether another event can occupy a free physical slot.</summary>
    internal bool HasFreeSlot => SourceCount < Capacity;

    /// <summary>Gets a value indicating whether a final-weakness expiry exists in the queue.</summary>
    internal bool HasFinalWeaknessEnd => _events.Any(item => item?.Kind == BattleScheduledEventKind.FinalWeaknessEnd);

    /// <summary>Gets a value indicating whether a fighter knockout is awaiting announcement.</summary>
    internal bool HasPendingKnockout => _events.Any(item => item?.Kind == BattleScheduledEventKind.KnockOut);

    /// <summary>Gets the number of occupied original-capacity slots.</summary>
    internal int SourceCount => BattleFinalQueueReservation.SourceCount(Count, _events);

    /// <summary>Clears the queue and initializes the normal or ambush opening.</summary>
    /// <param name="playerSpeed">Active player speed.</param>
    /// <param name="enemySpeed">Active enemy speed.</param>
    /// <param name="ambushChance">Encounter ambush chance, zero when disabled.</param>
    /// <param name="rng">Injected shared battle random source.</param>
    public void InitializeOpening(int playerSpeed, int enemySpeed, int ambushChance, IBattleRng rng)
        => InitializeOpening(playerSpeed, enemySpeed, ambushChance, playerLevel: 1, enemyLevel: 1, rng);

    /// <summary>Clears the queue and initializes the normal or source-level-scaled ambush opening.</summary>
    /// <param name="playerSpeed">Active player speed.</param>
    /// <param name="enemySpeed">Active enemy speed.</param>
    /// <param name="ambushChance">Raw encounter ambush chance, zero when disabled.</param>
    /// <param name="playerLevel">Level used by the source ambush scaling.</param>
    /// <param name="enemyLevel">Enemy level used by the source ambush scaling.</param>
    /// <param name="rng">Injected shared battle random source.</param>
    public void InitializeOpening(int playerSpeed, int enemySpeed, int ambushChance, int playerLevel, int enemyLevel, IBattleRng rng)
    {
        Reset();
        int playerDelay = BattleActionDelay.Calculate(BattleActionDelayKind.NormalTurn, playerSpeed, enemySpeed, 0, rng);
        if (BattleTurnSchedulerRules.IsAmbush(ambushChance, playerLevel, enemyLevel, rng))
        {
            EnqueueTurn(BattleSide.Enemy, 0);
            EnqueueTurn(BattleSide.Player, playerDelay / 2);
            return;
        }

        bool enemyFirst = (rng.NextValue() % 128) < (Math.Max(enemySpeed, 1) * 8 / Math.Max(playerSpeed, 1));
        EnqueueOpeningTurns(enemyFirst, playerDelay);
    }

    /// <summary>Enqueues one ordinary side turn, replacing that side's pending turn.</summary>
    /// <param name="side">Side receiving the turn.</param>
    /// <param name="delay">Relative delay before that turn.</param>
    public void EnqueueTurn(BattleSide side, int delay)
    {
        RemovePendingTurn(side);
        BattleTurnSchedulerRules.AddIfSpace(SourceCount, Capacity, () => Add(new BattleScheduledEvent(BattleTurnSchedulerRules.TurnKind(side), side, Math.Max(delay, 0))));
    }

    /// <summary>Calculates and enqueues one action-family turn.</summary>
    /// <param name="side">Side receiving the next turn.</param>
    /// <param name="kind">Qualified action delay family.</param>
    /// <param name="ownSpeed">Speed of that side.</param>
    /// <param name="otherSpeed">Speed of its opponent.</param>
    /// <param name="spirit">Spirit of that side.</param>
    /// <param name="rng">Injected shared battle random source.</param>
    public void EnqueueActionTurn(BattleSide side, BattleActionDelayKind kind, int ownSpeed, int otherSpeed, int spirit, IBattleRng rng) =>
        EnqueueTurn(side, BattleActionDelay.Calculate(kind, ownSpeed, otherSpeed, spirit, rng));

    /// <summary>Inserts an immediate event before every pending event.</summary>
    /// <param name="kind">Immediate event class.</param>
    /// <param name="side">Side associated with the event.</param>
    /// <param name="requestedDelay">The requested priority delay, normally one.</param>
    /// <param name="fighterSlot">Fighter affected by the priority event, or -1 for a side-wide event.</param>
    public void EnqueuePriority(BattleScheduledEventKind kind, BattleSide side, int requestedDelay, int fighterSlot = -1)
    {
        int shift = Math.Max(requestedDelay, 2);
        ShiftAll(shift);
        BattleTurnSchedulerRules.AddIfSpace(SourceCount, _finalReservation.Limit(kind, _events), () => Add(new BattleScheduledEvent(kind, side, 1, fighterSlot)));
    }

    /// <summary>Schedules the source final-weakness expiry after 3000 battle-time units.</summary>
    public void EnqueueFinalWeaknessEnd() =>
        BattleTurnSchedulerRules.AddIfSpace(SourceCount, Capacity, () => Add(new BattleScheduledEvent(BattleScheduledEventKind.FinalWeaknessEnd, BattleSide.Enemy, 3000)));

    /// <summary>Moves the first existing final-weakness expiry to one time unit without changing its slot.</summary>
    public void ExpediteFinalWeaknessEnd() => BattleFinalQueue.ExpediteWeakness(_events);

    /// <summary>Queues the active partner's source-priority forced return to its base form.</summary>
    /// <param name="fighterSlot">Active player slot selected when the enemy action landed.</param>
    public void EnqueueDedigivolve(int fighterSlot) =>
        EnqueuePriority(BattleScheduledEventKind.Dedigivolve, BattleSide.Player, requestedDelay: 1, fighterSlot);

    /// <summary>Schedules the timed return of a blast-transformed partner to its pre-blast form.</summary>
    /// <param name="fighterSlot">Active player slot that entered the blast form.</param>
    /// <param name="delay">Return delay derived from the permanent partner definition.</param>
    public void EnqueueBlastReturn(int fighterSlot, int delay) =>
        EnqueueControlExpiry(BattleScheduledEventKind.BlastReturn, BattleSide.Player, fighterSlot, delay);

    /// <summary>Creates or refreshes one fighter's pending poison damage event.</summary>
    /// <param name="side">Side containing the poisoned fighter.</param>
    /// <param name="fighterSlot">Slot of the poisoned fighter.</param>
    /// <param name="power">Stored poison strength.</param>
    public void EnqueuePoison(BattleSide side, int fighterSlot, int power)
    {
        int existing = Find(BattleScheduledEventKind.PoisonDamage, side, fighterSlot);
        if (existing >= 0 && _events[existing] is { } scheduled)
        {
            _events[existing] = scheduled with { Value = power };
            return;
        }

        BattleTurnSchedulerRules.AddIfSpace(SourceCount, _finalReservation.Limit(BattleScheduledEventKind.PoisonDamage, _events), () => Add(new BattleScheduledEvent(BattleScheduledEventKind.PoisonDamage, side, 1000, fighterSlot, power)));
    }

    /// <summary>Removes a fighter's pending poison damage event.</summary>
    /// <param name="side">Side containing the cured or knocked-out fighter.</param>
    /// <param name="fighterSlot">Slot of the fighter.</param>
    public void RemovePoison(BattleSide side, int fighterSlot) =>
        Remove(BattleScheduledEventKind.PoisonDamage, side, fighterSlot);

    /// <summary>Creates or refreshes the recurring recovery associated with one stable fighter slot.</summary>
    /// <param name="side">Side containing the recovered fighter.</param>
    /// <param name="fighterSlot">Stable slot that receives the recovery.</param>
    public void EnqueueAutoRecovery(BattleSide side, int fighterSlot)
    {
        int existing = Find(BattleScheduledEventKind.AutoRecovery, side, fighterSlot);
        if (existing >= 0 && _events[existing] is { } scheduled)
        {
            _events[existing] = scheduled with { Value = 0xBD };
            return;
        }

        if (SourceCount < Capacity)
        {
            Add(new BattleScheduledEvent(BattleScheduledEventKind.AutoRecovery, side, 1000, fighterSlot, 0xBD));
        }
    }

    /// <summary>Arms baseline equipment recovery for one stable fighter slot.</summary>
    /// <param name="side">Side containing the recovered fighter.</param>
    /// <param name="fighterSlot">Stable slot that receives the recovery.</param>
    public void EnqueueEquipmentRecovery(BattleSide side, int fighterSlot)
    {
        int existing = Find(BattleScheduledEventKind.AutoRecovery, side, fighterSlot);
        if (existing >= 0 && _events[existing] is { } scheduled)
        {
            _events[existing] = scheduled with { Value = 0xBD };
            return;
        }

        if (SourceCount < Capacity)
        {
            Add(new BattleScheduledEvent(BattleScheduledEventKind.AutoRecovery, side, 1000, fighterSlot));
        }
    }

    /// <summary>Restores equipment mode only on an already queued recovery event.</summary>
    /// <param name="side">Side containing the target.</param>
    /// <param name="fighterSlot">Stable target slot.</param>
    public void RestoreEquipmentRecovery(BattleSide side, int fighterSlot)
    {
        int existing = Find(BattleScheduledEventKind.AutoRecovery, side, fighterSlot);
        if (existing >= 0 && _events[existing] is { } scheduled)
        {
            _events[existing] = scheduled with { Value = 0 };
        }
    }

    /// <summary>Removes the recurring recovery associated with one stable fighter slot.</summary>
    /// <param name="side">Side containing the recovered fighter.</param>
    /// <param name="fighterSlot">Stable slot whose recovery is ending.</param>
    public void RemoveAutoRecovery(BattleSide side, int fighterSlot) =>
        Remove(BattleScheduledEventKind.AutoRecovery, side, fighterSlot);

    /// <summary>Removes events owned by a knocked-out fighter without moving other queue slots.</summary>
    /// <param name="side">Fighter side.</param>
    /// <param name="fighterSlot">Stable fighter slot.</param>
    public void RemoveFighterEvents(BattleSide side, int fighterSlot)
    {
        for (var index = 0; index < _events.Length; index++)
        {
            if (_events[index] is { } item && item.Side == side && item.FighterSlot == fighterSlot)
            {
                _events[index] = null;
                Count--;
            }
        }
    }

    /// <summary>Creates an expiry for the target or refreshes the side's fixed lookup slot.</summary>
    /// <param name="side">Side whose item recovery expires.</param>
    /// <param name="fighterSlot">Stable target slot selected when the item was used.</param>
    /// <param name="delay">Source-qualified delay until expiry.</param>
    public void EnqueueAutoRecoveryEnd(BattleSide side, int fighterSlot, int delay)
    {
        int lookupSlot = side == BattleSide.Player ? 0 : 1;
        int existing = Find(BattleScheduledEventKind.AutoRecoveryEnd, side, lookupSlot);
        if (existing >= 0 && _events[existing] is { } scheduled)
        {
            _events[existing] = scheduled with { Delay = Math.Max(delay, 0) };
            return;
        }

        if (SourceCount < Capacity)
        {
            Add(new BattleScheduledEvent(BattleScheduledEventKind.AutoRecoveryEnd, side, Math.Max(delay, 0), fighterSlot));
        }
    }

    /// <summary>Creates or refreshes a control-status expiry for one fighter.</summary>
    /// <param name="kind">Control-status expiry kind.</param>
    /// <param name="side">Side containing the affected fighter.</param>
    /// <param name="fighterSlot">Slot of the affected fighter.</param>
    /// <param name="delay">Qualified delay until the status ends.</param>
    public void EnqueueControlExpiry(BattleScheduledEventKind kind, BattleSide side, int fighterSlot, int delay)
    {
        int existing = Find(kind, side, fighterSlot);
        if (BattleTurnSchedulerRules.RefreshesInPlace(kind) && existing >= 0 && _events[existing] is { } scheduled)
        {
            _events[existing] = scheduled with { Delay = Math.Max(delay, 0) };
            return;
        }

        Remove(kind, side, fighterSlot);
        BattleTurnSchedulerRules.AddIfSpace(SourceCount, _finalReservation.Limit(kind, _events), () => Add(new BattleScheduledEvent(kind, side, Math.Max(delay, 0), fighterSlot)));
    }

    /// <summary>Creates or refreshes the pending expiry of the battle's temporary field boost.</summary>
    /// <param name="previousBoost">Field boost to restore when the expiry is due.</param>
    /// <param name="delay">Qualified delay until the field returns to its previous value.</param>
    public void EnqueueElementBoostExpiry(ElementBoost previousBoost, int delay)
    {
        ElementBoost originalBoost = PendingElementBoostRestore() ?? previousBoost;
        Remove(BattleScheduledEventKind.ElementBoostEnd, BattleSide.Player, fighterSlot: -1);
        Add(new BattleScheduledEvent(BattleScheduledEventKind.ElementBoostEnd, BattleSide.Player, Math.Max(delay, 0), PreviousBoost: originalBoost));
    }

    /// <summary>Removes one control-status expiry for a fighter.</summary>
    /// <param name="kind">Control-status expiry kind.</param>
    /// <param name="side">Side containing the affected fighter.</param>
    /// <param name="fighterSlot">Slot of the affected fighter.</param>
    public void RemoveControlExpiry(BattleScheduledEventKind kind, BattleSide side, int fighterSlot) =>
        Remove(kind, side, fighterSlot);

    /// <summary>Pops the next event using the slot-sensitive EU tie rule.</summary>
    /// <returns>The selected event with its pre-pop relative delay.</returns>
    public BattleScheduledEvent PopNext()
    {
        int index = FindNextIndex();
        var next = EventAt(index);
        Elapsed += next.Delay;
        ReduceAll(next.Delay);
        _events[index] = null;
        Count--;
        return next;
    }

    /// <summary>Advances a due recurring recovery without changing its physical queue slot.</summary>
    /// <returns>The selected recovery event before advancing time.</returns>
    public BattleScheduledEvent AdvanceRecovery() => AdvancePeriodic(BattleScheduledEventKind.AutoRecovery);

    /// <summary>Advances a due poison tick while retaining its queue slot.</summary>
    /// <returns>The selected poison event before advancing time.</returns>
    public BattleScheduledEvent AdvancePoison() => AdvancePeriodic(BattleScheduledEventKind.PoisonDamage);

    /// <summary>Gets the side of the next queued turn without mutating elapsed time.</summary>
    /// <returns>The next turn side.</returns>
    public BattleSide PeekNextTurnSide() => EventAt(FindNextIndex()).Side;

    /// <summary>Gets the delay remaining before a side's pending turn.</summary>
    /// <param name="side">Side to inspect.</param>
    /// <returns>Relative delay, or zero when no turn is pending.</returns>
    public int RemainingTurnDelay(BattleSide side) =>
        _events.FirstOrDefault(item => item?.Kind == BattleTurnSchedulerRules.TurnKind(side)).GetValueOrDefault().Delay;

    /// <summary>Reserves the final reaction extra slot before calculating its hit.</summary>
    /// <returns>Exclusive token or null if unavailable.</returns>
    internal object? ReserveFinalReactionSlot() => _finalReservation.Reserve(ref _events, ref _generations);

    /// <summary>Checks an outstanding final action token before preparing its hit.</summary>
    /// <param name="reservation">Previously acquired owner.</param>
    /// <returns>Whether the token remains current.</returns>
    internal bool OwnsFinalReservation(object reservation) => _finalReservation.Owns(reservation);

    /// <summary>Opens the owning final action insertion window.</summary>
    /// <param name="reservation">Exclusive action token.</param>
    internal void BeginFinalCommit(object reservation) => _finalReservation.Begin(reservation);

    /// <summary>Closes the owning final action insertion window.</summary>
    /// <param name="reservation">Exclusive action token.</param>
    internal void EndFinalCommit(object reservation) => _finalReservation.End(reservation);

    /// <summary>Retains the reservation across a presentation boundary.</summary>
    /// <param name="reservation">Exclusive action token.</param>
    internal void PauseFinalCommit(object reservation) => _finalReservation.Pause(reservation);

    /// <summary>Closes an insertion window, optionally retaining its token.</summary>
    /// <param name="reservation">Exclusive token, when one was reserved.</param>
    /// <param name="retain">Whether a later action phase still owns it.</param>
    internal void CloseFinalCommit(object? reservation, bool retain) => _finalReservation.Close(reservation, retain);

    /// <summary>Copies physical slots and generations for a prepared-action invariant.</summary>
    /// <returns>Detached queue stamp.</returns>
    internal BattleQueueStamp CaptureStamp() => new([.. _events], [.. _generations], Elapsed, Count);

    /// <summary>Checks that a prepared action still sees the same physical queue.</summary>
    /// <param name="stamp">Previously captured queue.</param>
    /// <returns>Whether every slot, generation, count and time match.</returns>
    internal bool MatchesStamp(BattleQueueStamp stamp) => stamp.Matches(_events, _generations, Elapsed, Count);

    /// <summary>Advances the first pending side turn without replacing its queue slot.</summary>
    /// <param name="side">Side whose pending turn is expedited.</param>
    internal void ExpeditePendingTurn(BattleSide side) => BattleFinalQueue.Expedite(_events, side);

    /// <summary>Checks whether the next selected event belongs to the given side.</summary>
    /// <param name="side">Side attempting an action.</param>
    /// <returns>Whether its turn is selected, without changing the queue.</returns>
    internal bool IsNextTurn(BattleSide side) => Count > 0 && NextKind == BattleTurnSchedulerRules.TurnKind(side);

    /// <summary>Tests whether a defense expiry can refresh or occupy a free slot.</summary>
    /// <param name="fighterSlot">Player slot receiving the expiry.</param>
    /// <returns>Whether insertion or refresh is possible.</returns>
    internal bool CanScheduleDefenseExpiry(int fighterSlot) => BattleTurnSchedulerRules.CanScheduleDefenseExpiry(_events, SourceCount, fighterSlot);

    /// <summary>Removes the first matching event while preserving duplicate slots.</summary>
    /// <param name="kind">Status event kind.</param>
    /// <param name="side">Owning side.</param>
    /// <param name="fighterSlot">Stable fighter slot.</param>
    internal void RemoveFirstStatus(BattleScheduledEventKind kind, BattleSide side, int fighterSlot) =>
        Count -= BattleTurnSchedulerRules.RemoveFirstStatus(_events, kind, side, fighterSlot);

    /// <summary>Removes a side's pending turn without touching other event identities.</summary>
    /// <param name="side">Side whose turn is being replaced.</param>
    internal void DiscardPendingTurn(BattleSide side) => RemovePendingTurn(side);

    /// <summary>Captures the next turn's physical identity before resolving an action.</summary>
    /// <param name="side">Executing side.</param>
    /// <param name="fighterSlot">Executing fighter's stable slot.</param>
    /// <returns>The current turn's identity, or null when the next event is not that side's turn.</returns>
    internal BattleTurnLease? CaptureNextTurn(BattleSide side, int fighterSlot)
    {
        if (Count == 0)
        {
            return null;
        }

        int index = FindNextIndex();
        BattleScheduledEvent item = EventAt(index);
        return BattleTurnLease.Create(item, index, _generations[index], side, fighterSlot, Elapsed);
    }

    /// <summary>Consumes an unchanged physical turn captured before action resolution.</summary>
    /// <param name="lease">Identity of the turn to consume.</param>
    internal void ConsumeCapturedTurn(BattleTurnLease lease)
    {
        lease.RequireCurrent(_events[lease.Index], _generations[lease.Index]);

        int elapsed = Math.Max(0, lease.DueAt - Elapsed);
        Elapsed += elapsed;
        ReduceAll(elapsed);
        _events[lease.Index] = null;
        Count--;
    }

    /// <summary>Finds a queued item recovery, preferring an indicated target when still present.</summary>
    /// <param name="preferred">Previously observed target, if any.</param>
    /// <returns>A queued item recovery, or null when none exists.</returns>
    internal BattleAutoRecovery? PendingItemRecovery(BattleAutoRecovery? preferred) =>
        BattleTurnSchedulerRules.PendingItemRecovery(_events, preferred);

    /// <summary>Advances a periodic event in its existing queue slot.</summary>
    /// <param name="kind">Expected periodic event kind.</param>
    /// <returns>The selected event before advancing time.</returns>
    private BattleScheduledEvent AdvancePeriodic(BattleScheduledEventKind kind)
    {
        int index = FindNextIndex();
        BattleScheduledEvent current = EventAt(index);
        if (current.Kind != kind)
        {
            throw new InvalidOperationException("The next event has an unexpected kind.");
        }

        Elapsed += current.Delay;
        ReduceAll(current.Delay);
        _events[index] = current with { Delay = 1000 };
        return current;
    }

    /// <summary>Clears events and elapsed simulation time.</summary>
    private void Reset()
    {
        Array.Clear(_events);
        _finalReservation.Reset();
        Count = 0;
        Elapsed = 0;
    }

    /// <summary>Gets the original field value retained by a pending refreshed field effect.</summary>
    /// <returns>The retained original field value, or <see langword="null"/> when none is pending.</returns>
    private ElementBoost? PendingElementBoostRestore()
    {
        foreach (BattleScheduledEvent? candidate in _events)
        {
            if (candidate is { Kind: BattleScheduledEventKind.ElementBoostEnd } pending)
            {
                return pending.PreviousBoost;
            }
        }

        return null;
    }

    /// <summary>Queues both opening turns after their single opening decision.</summary>
    /// <param name="enemyFirst">Whether the enemy begins.</param>
    /// <param name="playerDelay">The active player's normal family delay.</param>
    private void EnqueueOpeningTurns(bool enemyFirst, int playerDelay)
    {
        EnqueueTurn(enemyFirst ? BattleSide.Enemy : BattleSide.Player, 0);
        EnqueueTurn(enemyFirst ? BattleSide.Player : BattleSide.Enemy, playerDelay / 2);
    }

    /// <summary>Finds the next event while preserving the EU later-turn tie replacement rule.</summary>
    /// <returns>Index of the selected event.</returns>
    private int FindNextIndex()
    {
        if (Count == 0)
        {
            throw new InvalidOperationException("Battle event queue is empty.");
        }

        int best = Array.FindIndex(_events, item => item.HasValue);
        for (var index = best + 1; index < _events.Length; index++)
        {
            if (_events[index] is { } candidate && BattleTurnSchedulerRules.ShouldReplaceBest(EventAt(best), candidate))
            {
                best = index;
            }
        }

        return best;
    }

    /// <summary>Removes the pending ordinary turn of one side.</summary>
    /// <param name="side">Side whose turn is replaced.</param>
    private void RemovePendingTurn(BattleSide side)
    {
        for (var index = 0; index < _events.Length; index++)
        {
            if (_events[index]?.Kind == BattleTurnSchedulerRules.TurnKind(side))
            {
                _events[index] = null;
                Count--;
            }
        }
    }

    /// <summary>Removes all events matching one per-fighter status identity.</summary>
    /// <param name="kind">Kind of event to remove.</param>
    /// <param name="side">Affected side.</param>
    /// <param name="fighterSlot">Affected fighter slot.</param>
    private void Remove(BattleScheduledEventKind kind, BattleSide side, int fighterSlot)
    {
        for (var index = 0; index < _events.Length; index++)
        {
            if (_events[index] is { } item && item.Kind == kind && item.Side == side && item.FighterSlot == fighterSlot)
            {
                _events[index] = null;
                Count--;
            }
        }
    }

    /// <summary>Adds time to every pending event for a priority insertion.</summary>
    /// <param name="shift">Units added to pending events.</param>
    private void ShiftAll(int shift) => ReplaceDelays(item => item.Delay + shift);

    /// <summary>Finds one event identified by kind, side and stable fighter slot.</summary>
    /// <param name="kind">Event kind being matched.</param>
    /// <param name="side">Owning battle side.</param>
    /// <param name="fighterSlot">Stable fighter slot.</param>
    /// <returns>Backing queue index, or -1 when no matching event exists.</returns>
    private int Find(BattleScheduledEventKind kind, BattleSide side, int fighterSlot)
    {
        for (var index = 0; index < _events.Length; index++)
        {
            if (_events[index] is { } item && item.Kind == kind && item.Side == side && item.FighterSlot == fighterSlot)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Subtracts elapsed units from pending events after a pop.</summary>
    /// <param name="elapsed">Units removed from every remaining event.</param>
    private void ReduceAll(int elapsed) => ReplaceDelays(item => item.Delay - elapsed);

    /// <summary>Rewrites all event delays through one transformation.</summary>
    /// <param name="transform">Delay transformation.</param>
    private void ReplaceDelays(Func<BattleScheduledEvent, int> transform)
    {
        for (var index = 0; index < _events.Length; index++)
        {
            if (_events[index] is { } item)
            {
                _events[index] = item with { Delay = transform(item) };
            }
        }
    }

    /// <summary>Reads an occupied slot without allowing holes to become default events.</summary>
    /// <param name="index">Selected occupied slot.</param>
    /// <returns>The event in that slot.</returns>
    private BattleScheduledEvent EventAt(int index) =>
        _events[index] ?? throw new InvalidOperationException("Battle event slot is empty.");

    /// <summary>Adds one event to the first free slot without relocating existing events.</summary>
    /// <param name="item">Event to add.</param>
    private void Add(BattleScheduledEvent item)
    {
        int limit = _finalReservation.Limit(item.Kind, _events);
        int free = Array.FindIndex(_events, 0, limit, entry => !entry.HasValue);
        if (free < 0)
        {
            throw new InvalidOperationException("Battle event queue capacity exceeded.");
        }

        _events[free] = item;
        _generations[free]++;
        Count++;
    }
}
