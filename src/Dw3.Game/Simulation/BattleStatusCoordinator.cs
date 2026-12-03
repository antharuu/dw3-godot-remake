namespace Dw3Production.Simulation;

/// <summary>Coordinates persistent poison and control statuses for one battle without owning its turn flow.</summary>
/// <param name="state">Battle exposing fighters, outcome checks and active slots.</param>
/// <param name="scheduler">Battle event queue containing status events.</param>
public sealed class BattleStatusCoordinator(BattleState state, BattleTurnScheduler scheduler)
{
    /// <summary>Attempts to poison the opposing active fighter using the qualified poison resistance roll.</summary>
    /// <param name="attackerSide">Side inflicting poison.</param>
    /// <param name="chance">Base application chance.</param>
    /// <param name="power">Stored periodic poison strength.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether poison was applied or refreshed.</returns>
    public bool InflictPoison(BattleSide attackerSide, int chance, int power, IBattleRng rng)
    {
        if (attackerSide == BattleSide.Player && state.Blocks[BattleConst.BlockPoison] != 0)
        {
            return false;
        }

        BattleFighter? attacker = state.FighterFor(attackerSide);
        BattleFighter? target = state.FighterFor(BattlePoisonRules.Opposite(attackerSide));
        if (attacker is not { IsKnockedOut: false } || target is not { IsKnockedOut: false })
        {
            return false;
        }

        attacker.RefreshStats();
        target.RefreshStats();
        if (!BattlePoisonRules.RollSucceeds(chance, attacker, target, rng))
        {
            return false;
        }

        BattleSide targetSide = BattlePoisonRules.Opposite(attackerSide);
        target.Flags |= FighterFlags.Poisoned;
        scheduler.EnqueuePoison(targetSide, state.ActiveSlot(targetSide), attacker.Special ? power * 2 : power);
        return true;
    }

    /// <summary>Applies a technique's marked status after a damaging hit, when supported.</summary>
    /// <param name="side">Attacking side.</param>
    /// <param name="tech">Technique used.</param>
    /// <param name="damage">Applied hit damage.</param>
    /// <param name="events">Frozen hit events.</param>
    /// <param name="rng">Battle stream.</param>
    /// <returns>Whether this effect uses the marked-status path.</returns>
    public bool ApplyMarkedFromSequence(BattleSide side, TechData tech, int damage, IReadOnlyList<BattleHitEvent> events, IBattleRng rng)
    {
        if (BattleTechniqueStatusDecision.BlockFor(tech.Effect) < 0)
        {
            return false;
        }

        if (damage > 0 && events.Count > 0 && !events[0].TargetDefeated)
        {
            ApplyMarkedTechniqueStatus(side, tech.Effect, events[0].StatusStrength, rng);
        }

        return true;
    }

    /// <summary>Applies a previously marked technique status without rolling its chance again.</summary>
    /// <param name="side">Attacking side.</param>
    /// <param name="effect">Marked status effect.</param>
    /// <param name="strength">Previously resolved strength.</param>
    /// <param name="rng">Battle stream used for an applicable expiry.</param>
    public void ApplyMarkedTechniqueStatus(BattleSide side, int effect, int strength, IBattleRng rng)
    {
        BattleSide targetSide = BattlePoisonRules.Opposite(side);
        BattleFighter? attacker = state.FighterFor(side);
        BattleFighter? target = state.FighterFor(targetSide);
        if (strength == 0 || attacker is null || target is not { IsKnockedOut: false })
        {
            return;
        }

        if (effect == BattleTechniqueEffect.Poison)
        {
            target.Flags |= FighterFlags.Poisoned;
            scheduler.EnqueuePoison(targetSide, state.ActiveSlot(targetSide), strength);
            return;
        }

        BattleControlStatusDefinition definition = effect switch
        {
            BattleTechniqueEffect.Paralysis => new(FighterFlags.Paralyzed, BattleScheduledEventKind.ParalysisEnd, Resist.Paralysis, 4),
            BattleTechniqueEffect.Confusion => new(FighterFlags.Confused, BattleScheduledEventKind.ConfusionEnd, Resist.Confusion, 3),
            BattleTechniqueEffect.Sleep => new(FighterFlags.Asleep, BattleScheduledEventKind.SleepEnd, Resist.Sleep, 2),
            _ => throw new ArgumentOutOfRangeException(nameof(effect)),
        };
        target.Flags |= definition.Flag;
        StoreStrength(target, definition.ExpiryKind, strength);
        state.LastControlStrength = strength;
        int delay = BattleControlStatusRules.ExpiryDelay(definition.ExpiryKind, attacker, target, strength, rng);
        scheduler.EnqueueControlExpiry(definition.ExpiryKind, targetSide, state.ActiveSlot(targetSide), delay);
    }

    /// <summary>Cures poison from one fighter and removes its scheduled periodic damage.</summary>
    /// <param name="side">Side containing the cured fighter.</param>
    /// <param name="fighterSlot">Slot of the cured fighter.</param>
    public void CurePoison(BattleSide side, int fighterSlot)
    {
        BattleFighter? fighter = state.FighterAt(side, fighterSlot);
        if (fighter is not null)
        {
            fighter.Flags &= ~FighterFlags.Poisoned;
        }

        scheduler.RemovePoison(side, fighterSlot);
    }

    /// <summary>Attempts to apply one control status and refreshes exactly one expiry event on success.</summary>
    /// <param name="attackerSide">Side applying the status.</param>
    /// <param name="chance">Base application chance.</param>
    /// <param name="strength">Source status strength.</param>
    /// <param name="definition">Status-specific flag, event and resistance mapping.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether the status was applied.</returns>
    public bool InflictControl(BattleSide attackerSide, int chance, int strength, BattleControlStatusDefinition definition, IBattleRng rng)
    {
        if (attackerSide == BattleSide.Player && IsEncounterBlocked(definition.Flag))
        {
            return false;
        }

        BattleFighter? attacker = state.FighterFor(attackerSide);
        BattleFighter? target = state.FighterFor(BattlePoisonRules.Opposite(attackerSide));
        if (attacker is not { IsKnockedOut: false } || target is not { IsKnockedOut: false })
        {
            return false;
        }

        attacker.RefreshStats();
        target.RefreshStats();
        if (!BattleControlStatusRules.RollSucceeds(chance, attacker, target, definition.StatusResistance, definition.ElementResistance, rng))
        {
            return false;
        }

        BattleSide targetSide = BattlePoisonRules.Opposite(attackerSide);
        int appliedStrength = attacker.Special ? strength * 2 : strength;
        target.Flags |= definition.Flag;
        StoreStrength(target, definition.ExpiryKind, appliedStrength);
        state.LastControlStrength = appliedStrength;
        int delay = BattleControlStatusRules.ExpiryDelay(definition.ExpiryKind, attacker, target, appliedStrength, rng);
        scheduler.EnqueueControlExpiry(definition.ExpiryKind, targetSide, state.ActiveSlot(targetSide), delay);
        return true;
    }

    /// <summary>Applies direct item confusion and refreshes its status expiry without a technique resistance roll.</summary>
    /// <param name="sourceSide">Side using the direct item.</param>
    /// <param name="targetSide">Side receiving the item status.</param>
    /// <param name="strength">Source confusion strength stored on success.</param>
    /// <returns>Whether a living non-confused target received the status.</returns>
    public bool ApplyDirectConfusion(BattleSide sourceSide, BattleSide targetSide, int strength)
    {
        BattleFighter? source = state.FighterFor(sourceSide);
        BattleFighter? target = state.FighterFor(targetSide);
        if (source is not { IsKnockedOut: false } || target is not { IsKnockedOut: false } || (target.Flags & FighterFlags.Confused) != 0)
        {
            return false;
        }

        int appliedStrength = source.Special ? strength * 2 : strength;
        target.Flags |= FighterFlags.Confused;
        target.Confusion = appliedStrength;
        state.LastControlStrength = appliedStrength;
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.ConfusionEnd, targetSide, state.ActiveSlot(targetSide), 3000);
        return true;
    }

    /// <summary>Applies or refreshes source item confusion with its random expiry.</summary>
    /// <param name="targetSide">Side receiving the status.</param>
    /// <param name="strength">Item's decoded confusion strength.</param>
    /// <param name="rng">Shared battle stream for the expiry.</param>
    /// <returns>Whether the living target received or refreshed the status.</returns>
    public bool ApplyItemConfusion(BattleSide targetSide, int strength, IBattleRng rng)
    {
        BattleFighter? target = state.FighterFor(targetSide);
        if (target is not { IsKnockedOut: false })
        {
            return false;
        }

        int delay = BattleActionDelay.Calculate(BattleActionDelayKind.RandomStatusExpiry, 0, 0, 0, rng);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.ConfusionEnd, targetSide, state.ActiveSlot(targetSide), delay);
        target.Flags |= FighterFlags.Confused;
        target.Confusion = strength;
        return true;
    }

    /// <summary>Clears every control status and its expiry events from one fighter.</summary>
    /// <param name="side">Side containing the cured fighter.</param>
    /// <param name="fighterSlot">Slot of the cured fighter.</param>
    public void CureControlStatuses(BattleSide side, int fighterSlot)
    {
        BattleFighter? fighter = state.FighterAt(side, fighterSlot);
        if (fighter is not null)
        {
            fighter.Flags &= ~(FighterFlags.Paralyzed | FighterFlags.Confused | FighterFlags.Asleep);
            fighter.Paralysis = 0;
            fighter.Confusion = 0;
            fighter.Sleep = 0;
        }

        RemoveControlExpiries(side, fighterSlot);
    }

    /// <summary>Tests whether the active player loses its turn to paralysis.</summary>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether paralysis consumed the turn.</returns>
    public bool LosesPlayerTurnToParalysis(IBattleRng rng)
    {
        BattleFighter? fighter = state.ActivePlayerFighter;
        if (fighter is not { IsKnockedOut: false } || (fighter.Flags & FighterFlags.Paralyzed) == 0)
        {
            return false;
        }

        fighter.RefreshStats();
        return BattleControlStatusRules.LosesTurnToParalysis(fighter, rng);
    }

    /// <summary>Tests whether the active enemy loses its turn to paralysis.</summary>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether paralysis consumed the turn.</returns>
    public bool LosesEnemyTurnToParalysis(IBattleRng rng)
    {
        BattleFighter? fighter = state.ActiveEnemyFighter;
        if (fighter is not { IsKnockedOut: false } || (fighter.Flags & FighterFlags.Paralyzed) == 0)
        {
            return false;
        }

        fighter.RefreshStats();
        return BattleControlStatusRules.LosesTurnToParalysis(fighter, rng);
    }

    /// <summary>Tests whether a hit wakes the active fighter of one side.</summary>
    /// <param name="side">Side whose active fighter received the hit.</param>
    /// <param name="damage">Resolved damage value.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether sleep ended.</returns>
    public bool TryWakeOnHit(BattleSide side, int damage, IBattleRng rng)
    {
        BattleFighter? fighter = state.FighterFor(side);
        if (fighter is not { IsKnockedOut: false } || (fighter.Flags & FighterFlags.Asleep) == 0)
        {
            return false;
        }

        fighter.RefreshStats();
        if (!BattleControlStatusRules.WakesFromHit(fighter, damage, rng))
        {
            return false;
        }

        ClearSleep(side, state.ActiveSlot(side));
        return true;
    }

    /// <summary>Consumes all status events due before the next ordinary action.</summary>
    /// <returns>Whether at least one status event was processed.</returns>
    public bool ProcessDueEvents()
    {
        bool any = false;
        while (scheduler.Count > 0 && IsStatusEvent(scheduler.NextKind))
        {
            BattleScheduledEvent scheduled = scheduler.NextKind == BattleScheduledEventKind.PoisonDamage
                ? scheduler.AdvancePoison()
                : scheduler.PopNext();
            ProcessEvent(scheduled);
            any = true;
        }

        return any;
    }

    /// <summary>Stores one control-status strength in its matching fighter field.</summary>
    /// <param name="fighter">Fighter receiving the status.</param>
    /// <param name="kind">Expiry event identifying the status.</param>
    /// <param name="strength">Strength to store.</param>
    private static void StoreStrength(BattleFighter fighter, BattleScheduledEventKind kind, int strength)
    {
        switch (kind)
        {
            case BattleScheduledEventKind.ParalysisEnd:
                fighter.Paralysis = strength;
                break;
            case BattleScheduledEventKind.ConfusionEnd:
                fighter.Confusion = strength;
                break;
            case BattleScheduledEventKind.SleepEnd:
                fighter.Sleep = strength;
                break;
        }
    }

    /// <summary>Gets whether a queued event changes a persistent status.</summary>
    /// <param name="kind">Scheduled event kind.</param>
    /// <returns>Whether the event is a status event.</returns>
    private static bool IsStatusEvent(BattleScheduledEventKind kind) =>
        kind is BattleScheduledEventKind.PoisonDamage or BattleScheduledEventKind.ParalysisEnd or BattleScheduledEventKind.ConfusionEnd or BattleScheduledEventKind.SleepEnd;

    /// <summary>Tests whether the encounter forbids the player-originated control status represented by one fighter flag.</summary>
    /// <param name="flag">Control status flag that a technique would apply.</param>
    /// <returns>Whether the matching encounter block is nonzero.</returns>
    private bool IsEncounterBlocked(int flag)
    {
        int block = flag switch
        {
            FighterFlags.Paralyzed => BattleConst.BlockParalysis,
            FighterFlags.Confused => BattleConst.BlockConfusion,
            FighterFlags.Asleep => BattleConst.BlockSleep,
            _ => -1,
        };
        return block >= 0 && state.Blocks[block] != 0;
    }

    /// <summary>Processes one persistent-status event.</summary>
    /// <param name="scheduled">Due event.</param>
    private void ProcessEvent(BattleScheduledEvent scheduled)
    {
        if (scheduled.Kind == BattleScheduledEventKind.PoisonDamage)
        {
            ProcessPoisonDamage(scheduled);
            return;
        }

        ClearExpiredControl(scheduled);
    }

    /// <summary>Resolves one poison tick and re-arms it while its fighter can still receive ticks.</summary>
    /// <param name="scheduled">Due poison event.</param>
    private void ProcessPoisonDamage(BattleScheduledEvent scheduled)
    {
        BattleFighter? fighter = state.FighterAt(scheduled.Side, scheduled.FighterSlot);
        if (fighter is null || (fighter.Flags & FighterFlags.Poisoned) == 0 || fighter.IsKnockedOut)
        {
            scheduler.RemovePoison(scheduled.Side, scheduled.FighterSlot);
            return;
        }

        if (state.ActiveSlot(scheduled.Side) == scheduled.FighterSlot)
        {
            fighter.RefreshStats();
            fighter.TakeDamage(BattlePoisonRules.Damage(scheduled.Value, fighter));
            state.QueueKnockout(scheduled.Side, fighter);
            state.CheckOutcome();
            state.ResolveEnemyReserve();
        }
    }

    /// <summary>Clears the control status matching a due expiry event.</summary>
    /// <param name="scheduled">Due expiry event.</param>
    private void ClearExpiredControl(BattleScheduledEvent scheduled)
    {
        BattleFighter? fighter = state.FighterAt(scheduled.Side, scheduled.FighterSlot);
        if (fighter is null)
        {
            return;
        }

        switch (scheduled.Kind)
        {
            case BattleScheduledEventKind.ParalysisEnd:
                fighter.Flags &= ~FighterFlags.Paralyzed;
                fighter.Paralysis = 0;
                break;
            case BattleScheduledEventKind.ConfusionEnd:
                fighter.Flags &= ~FighterFlags.Confused;
                fighter.Confusion = 0;
                break;
            case BattleScheduledEventKind.SleepEnd:
                fighter.Flags &= ~FighterFlags.Asleep;
                fighter.Sleep = 0;
                break;
        }
    }

    /// <summary>Clears sleep and removes its expiry event.</summary>
    /// <param name="side">Side containing the fighter.</param>
    /// <param name="fighterSlot">Slot of the fighter to wake.</param>
    private void ClearSleep(BattleSide side, int fighterSlot)
    {
        BattleFighter? fighter = state.FighterAt(side, fighterSlot);
        if (fighter is not null)
        {
            fighter.Flags &= ~FighterFlags.Asleep;
            fighter.Sleep = 0;
        }

        scheduler.RemoveControlExpiry(BattleScheduledEventKind.SleepEnd, side, fighterSlot);
    }

    /// <summary>Removes all control expiry events for one fighter.</summary>
    /// <param name="side">Side containing the fighter.</param>
    /// <param name="fighterSlot">Slot of the fighter being cured.</param>
    private void RemoveControlExpiries(BattleSide side, int fighterSlot)
    {
        scheduler.RemoveControlExpiry(BattleScheduledEventKind.ParalysisEnd, side, fighterSlot);
        scheduler.RemoveControlExpiry(BattleScheduledEventKind.ConfusionEnd, side, fighterSlot);
        scheduler.RemoveControlExpiry(BattleScheduledEventKind.SleepEnd, side, fighterSlot);
    }
}
