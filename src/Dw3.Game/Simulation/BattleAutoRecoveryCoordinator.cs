namespace Dw3Production.Simulation;

/// <summary>Schedules and consumes the persistent automatic recovery granted by item-tech 0xBD.</summary>
/// <param name="state">Battle state containing the recovery target and observable pending marker.</param>
/// <param name="scheduler">Relative-time queue shared with turns and other battle events.</param>
public sealed class BattleAutoRecoveryCoordinator(BattleState state, BattleTurnScheduler scheduler)
{
    /// <summary>Arms a stable target's recurring recovery and refreshes its expiry without duplicating either event.</summary>
    /// <param name="recovery">Owner, stable target slot and source technique identity.</param>
    public void Arm(BattleAutoRecovery recovery) => Arm(recovery, state.BattleRng);

    /// <summary>Arms or refreshes recovery using the caller's current random stream.</summary>
    /// <param name="recovery">Owner and stable target.</param>
    /// <param name="rng">Stream used for expiry.</param>
    public void Arm(BattleAutoRecovery recovery, IBattleRng rng)
    {
        BattleFighter? fighter = state.FighterAt(recovery.Side, recovery.FighterSlot);
        if (fighter is not { IsKnockedOut: false })
        {
            return;
        }

        fighter.RefreshStats();
        scheduler.EnqueueAutoRecoveryEnd(recovery.Side, recovery.FighterSlot, ExpiryDelay(fighter, rng));
        scheduler.EnqueueAutoRecovery(recovery.Side, recovery.FighterSlot);
        BattleAutoRecovery? pending = scheduler.PendingItemRecovery(recovery);
        state.PendingAutoRecovery = pending == recovery ? pending : scheduler.PendingItemRecovery(state.PendingAutoRecovery);
    }

    /// <summary>Checks every present player for recovery equipment at battle opening.</summary>
    public void ArmOpeningEquipment()
    {
        for (int slot = 0; slot < state.Players.Length; slot++)
        {
            RearmEquipment(slot);
        }
    }

    /// <summary>Arms equipment recovery for an equipped player slot without consuming randomness.</summary>
    /// <param name="slot">Stable player slot.</param>
    public void RearmEquipment(int slot)
    {
        if (state.Players[slot]?.HasRecoveryEquipment == true)
        {
            scheduler.EnqueueEquipmentRecovery(BattleSide.Player, slot);
        }
    }

    /// <summary>Consumes all queued automatic recovery events that are due before an ordinary action.</summary>
    /// <returns>Whether at least one recovery or expiry event ran.</returns>
    public bool ProcessDueEvents() => ProcessDueEvents(state.BattleRng);

    /// <summary>Consumes due recovery events with the current action's random stream.</summary>
    /// <param name="rng">Battle stream at the scheduling boundary.</param>
    /// <returns>Whether at least one recovery or expiry event ran.</returns>
    public bool ProcessDueEvents(IBattleRng rng)
    {
        bool any = false;
        while (scheduler.Count > 0 && IsRecoveryEvent(scheduler.NextKind))
        {
            BattleScheduledEvent scheduled = scheduler.NextKind == BattleScheduledEventKind.AutoRecovery
                ? scheduler.AdvanceRecovery()
                : scheduler.PopNext();
            ProcessEvent(scheduled, rng);
            any = true;
        }

        return any;
    }

    /// <summary>Applies ordinary knockout cleanup to the fighter identified by the damage event.</summary>
    /// <param name="side">Fallen fighter's side.</param>
    /// <param name="fighter">Fighter that may have just fallen.</param>
    public void AnnounceKnockout(BattleSide side, BattleFighter fighter)
    {
        BattleFighter?[] fighters = side == BattleSide.Player ? state.Players : state.Enemies;
        int slot = Array.IndexOf(fighters, fighter);
        if (slot < 0 || !fighter.IsKnockedOut)
        {
            return;
        }

        scheduler.RemoveFighterEvents(side, slot);
        ClearPendingRecovery(side, slot);
        if (side == BattleSide.Player && fighter.Special)
        {
            fighter.Special = false;
            scheduler.EnqueuePriority(BattleScheduledEventKind.SpecialEnd, side, 1, slot);
        }

        fighter.Flags = 0;
        fighter.Charge = 0;
        fighter.Paralysis = 0;
        fighter.Confusion = 0;
        fighter.Sleep = 0;
    }

    /// <summary>Tests whether a defeated enemy may be replaced after its announcement.</summary>
    /// <param name="fighter">Current enemy fighter.</param>
    /// <returns>True when a fallen fighter has no outstanding knockout.</returns>
    internal bool CanResolveEnemyReserve(BattleFighter? fighter) => fighter is { IsKnockedOut: true } && !scheduler.HasPendingKnockout;

    /// <summary>Returns whether outcome calculation is permitted at this queue boundary.</summary>
    /// <param name="outcome">Existing outcome.</param>
    /// <returns>False while an outcome is set or a knockout is awaiting announcement.</returns>
    internal bool CanCheckOutcome(BattleOutcome outcome) => outcome == BattleOutcome.None && !scheduler.HasPendingKnockout;

    /// <summary>Dispatches an ordinary knockout immediately for callers without presentation phases.</summary>
    /// <param name="deferred">Whether a presentation owns the dispatch boundary.</param>
    internal void ProcessIfImmediate(bool deferred)
    {
        if (!deferred)
        {
            _ = ProcessPendingKnockout();
        }
    }

    /// <summary>Consumes one pending ordinary knockout after its action has finished.</summary>
    /// <returns>Whether a knockout was consumed.</returns>
    internal bool ProcessPendingKnockout()
    {
        if (scheduler.Count == 0 || scheduler.NextKind != BattleScheduledEventKind.KnockOut || IsUnimplementedFinalEnemy())
        {
            return false;
        }

        BattleScheduledEvent scheduled = scheduler.PopNext();
        BattleFighter? fighter = state.FighterAt(scheduled.Side, scheduled.FighterSlot);
        if (fighter is not null)
        {
            AnnounceKnockout(scheduled.Side, fighter);
        }

        state.CheckOutcome();
        state.ResolveEnemyReserve();
        return true;
    }

    /// <summary>Queues the fallen fighter for later knockout announcement.</summary>
    /// <param name="side">Fallen fighter's side.</param>
    /// <param name="fighter">Original fallen fighter.</param>
    internal void QueueKnockout(BattleSide side, BattleFighter fighter)
    {
        BattleFighter?[] fighters = side == BattleSide.Player ? state.Players : state.Enemies;
        int slot = Array.IndexOf(fighters, fighter);
        if (slot >= 0 && fighter.IsKnockedOut)
        {
            scheduler.EnqueuePriority(BattleScheduledEventKind.KnockOut, side, 1, slot);
        }
    }

    /// <summary>Calculates auto-recovery expiry from active spirit and one 0..2000 draw, with a minimum of 1001.</summary>
    /// <param name="fighter">Fighter whose resolved spirit qualifies the expiry.</param>
    /// <param name="rng">Battle stream supplying the expiry roll.</param>
    /// <returns>Delay in battle-time units.</returns>
    private static int ExpiryDelay(BattleFighter fighter, IBattleRng rng) =>
        BattleActionDelay.Calculate(BattleActionDelayKind.AutoRecovery, 0, 0, BattleFighterTiming.SpiritOf(fighter), rng);

    /// <summary>Tests whether a scheduled event belongs to this coordinator.</summary>
    /// <param name="kind">Scheduled event kind.</param>
    /// <returns>Whether the event is an item auto-recovery tick or expiry.</returns>
    private static bool IsRecoveryEvent(BattleScheduledEventKind kind) =>
        kind is BattleScheduledEventKind.AutoRecovery or BattleScheduledEventKind.AutoRecoveryEnd;

    /// <summary>Maps the source recovery technique identity to the random big-recovery formula.</summary>
    /// <param name="fighter">Fighter whose maximum HP defines the source percentage.</param>
    /// <param name="techniqueId">Technique identity stored in the recovery event.</param>
    /// <param name="rng">Battle stream used for the recovery roll.</param>
    /// <returns>The qualified recovery amount.</returns>
    private static int RecoveryAmount(BattleFighter fighter, int techniqueId, IBattleRng rng)
    {
        int range = techniqueId == 0xBD ? 9 : 5;
        int basePercent = techniqueId == 0xBD ? 8 : 4;
        return Math.Min((fighter.MaxHp * ((rng.NextValue() % range) + basePercent)) / 128, 9999);
    }

    /// <summary>Identifies the final-battle enemy transition that is not modelled yet.</summary>
    /// <returns>True when ordinary knockout processing must not run.</returns>
    private bool IsUnimplementedFinalEnemy() => state.Kind == 4 && scheduler.PeekNextTurnSide() == BattleSide.Enemy;

    /// <summary>Dispatches one due recovery event.</summary>
    /// <param name="scheduled">Event selected by the shared scheduler.</param>
    /// <param name="rng">Battle stream at the scheduling boundary.</param>
    private void ProcessEvent(BattleScheduledEvent scheduled, IBattleRng rng)
    {
        if (scheduled.Kind == BattleScheduledEventKind.AutoRecovery)
        {
            Recover(scheduled, rng);
            return;
        }

        RestoreEquipmentRecoveryOrRemove(scheduled);
    }

    /// <summary>Applies a queued recovery tick to its original existing target, including a target already at zero HP.</summary>
    /// <param name="scheduled">Stable target selected at activation.</param>
    /// <param name="rng">Battle stream used for the tick.</param>
    private void Recover(BattleScheduledEvent scheduled, IBattleRng rng)
    {
        BattleFighter? fighter = state.FighterAt(scheduled.Side, scheduled.FighterSlot);
        if (fighter is null)
        {
            scheduler.RemoveAutoRecovery(scheduled.Side, scheduled.FighterSlot);
            ClearPendingRecovery(scheduled.Side, scheduled.FighterSlot);
            return;
        }

        int amount = RecoveryAmount(fighter, scheduled.Value, rng);
        if (fighter.Hp < fighter.MaxHp)
        {
            fighter.Hp = Math.Min(fighter.Hp + amount, fighter.MaxHp);
        }
    }

    /// <summary>Restores baseline equipment recovery after item expiry or removes a recovery owned only by item-tech 0xBD.</summary>
    /// <param name="scheduled">Expired item recovery event with its stable identity.</param>
    private void RestoreEquipmentRecoveryOrRemove(BattleScheduledEvent scheduled)
    {
        BattleFighter? fighter = state.FighterAt(scheduled.Side, scheduled.FighterSlot);
        if (scheduled.Side == BattleSide.Player && fighter?.HasRecoveryEquipment == true)
        {
            scheduler.RestoreEquipmentRecovery(scheduled.Side, scheduled.FighterSlot);
        }
        else
        {
            scheduler.RemoveAutoRecovery(scheduled.Side, scheduled.FighterSlot);
        }

        ClearPendingRecovery(scheduled.Side, scheduled.FighterSlot);
    }

    /// <summary>Tests whether this coordinator still owns the stable recovery target.</summary>
    /// <param name="side">Recovery owner side.</param>
    /// <param name="fighterSlot">Stable recovery target slot.</param>
    /// <returns>Whether the matching pending marker is active.</returns>
    private bool HasPendingRecovery(BattleSide side, int fighterSlot) =>
        state.PendingAutoRecovery is { } recovery && recovery.Side == side && recovery.FighterSlot == fighterSlot;

    /// <summary>Clears a pending marker only when the consumed event belongs to its stable target.</summary>
    /// <param name="side">Recovery owner side.</param>
    /// <param name="fighterSlot">Stable recovery target slot.</param>
    private void ClearPendingRecovery(BattleSide side, int fighterSlot)
    {
        if (HasPendingRecovery(side, fighterSlot))
        {
            state.PendingAutoRecovery = scheduler.PendingItemRecovery(null);
        }
    }
}
