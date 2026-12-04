namespace Dw3Production.Simulation;

/// <summary>Coordinates the final fighter's weakness lifecycle with the battle event queue.</summary>
/// <param name="state">Owning battle state.</param>
internal sealed class BattleFinalWeaknessCoordinator(BattleState state)
{
    private const int FinalFighterId = 467;
    private readonly BattleFinalWeaknessCounter _counter = new();
    private object? _restorationReservation;

    /// <summary>Gets a value indicating whether another action owns restoration capacity.</summary>
    internal bool RestorationBlocked { get; private set; }

    /// <summary>Gets a value indicating whether the final fighter is in the weakness lifecycle.</summary>
    internal bool Weakened => _counter.Weakened;

    /// <summary>Starts the restoration announcement after the weakness expiry has been consumed.</summary>
    /// <param name="rng">Shared battle random stream.</param>
    /// <returns>Whether a restoration turn was selected.</returns>
    internal bool TryBeginRestoration(IBattleRng rng)
    {
        RestorationBlocked = false;
        if (state.Kind != 6 || !Weakened || state.GetTechniqueScheduler().HasFinalWeaknessEnd)
        {
            return false;
        }

        if (state.BattleId == 0x144)
        {
            _restorationReservation = state.GetTechniqueScheduler().ReserveFinalReactionSlot();
            if (_restorationReservation is null)
            {
                RestorationBlocked = true;
                return false;
            }
        }

        try
        {
            if (!state.BeginEnemyTurn())
            {
                ReleaseRestoration();
                return false;
            }

            _ = _counter.ExpiryDispatched();
            _ = _counter.RestoringAttackStarted();
            state.AdvanceEnemyTurn(rng);
            return true;
        }
        catch
        {
            ReleaseRestoration();
            throw;
        }
    }

    /// <summary>Transfers a retained restoration reservation to the prepared hit.</summary>
    /// <param name="rng">Action random stream.</param>
    /// <returns>Prepared action or null if its technique is unavailable.</returns>
    internal ActionSequenceContext? StartRestoration(IBattleRng rng)
    {
        try
        {
            var context = BattleFinalRestorationAction.Start(state, rng, reservation: _restorationReservation);
            if (context is not null)
            {
                _restorationReservation = null;
            }

            return context;
        }
        catch
        {
            ReleaseRestoration();
            throw;
        }
    }

    /// <summary>Releases an announcement-owned token when its flow is replaced.</summary>
    internal void Close() => ReleaseRestoration();

    /// <summary>Consumes and reschedules an enemy turn while the weakness expiry remains queued.</summary>
    /// <param name="rng">Shared battle random stream.</param>
    /// <returns>Whether a weakened enemy's turn was skipped.</returns>
    internal bool TrySkipEnemyTurn(IBattleRng rng)
    {
        if (state.Kind != 6 || !Weakened || !state.GetTechniqueScheduler().HasFinalWeaknessEnd || !state.BeginEnemyTurn())
        {
            return false;
        }

        state.AdvanceEnemyTurn(rng);
        return true;
    }

    /// <summary>Dispatches a selected weakness expiry and prioritizes the enemy's restoration turn.</summary>
    internal void DispatchExpiry()
    {
        BattleTurnScheduler scheduler = state.GetTechniqueScheduler();
        if (scheduler.Count == 0 || scheduler.NextKind != BattleScheduledEventKind.FinalWeaknessEnd)
        {
            return;
        }

        _ = scheduler.PopNext();
        _ = _counter.ExpiryDispatched();
        if (state.ActiveEnemyFighter is { } enemy)
        {
            enemy.Boosts[1] = 0;
            enemy.Boosts[3] = 0;
            enemy.RefreshStats();
        }

        scheduler.DiscardPendingTurn(BattleSide.Enemy);
        scheduler.EnqueuePriority(BattleScheduledEventKind.EnemyTurn, BattleSide.Enemy, 1);
    }

    /// <summary>Observes one started action and applies the source weakness on its third damaging player action.</summary>
    /// <param name="context">Frozen action result.</param>
    internal void Started(ActionSequenceContext context)
    {
        int damage = context.HitEvents.Where(hit => !hit.IsCounter).Sum(hit => hit.FormulaDamage);
        if (!_counter.RecordAttack(state.Kind, context.AttackerSide, damage))
        {
            return;
        }

        BattleFighter target = state.ActiveEnemyFighter ?? throw new InvalidOperationException("Final enemy is absent.");
        BattleFighter source = state.Enemies.FirstOrDefault(fighter => fighter?.Id == FinalFighterId)
            ?? throw new InvalidOperationException("Final enemy source statistics are absent.");
        target.Boosts[1] = -source.SourceEnemyStats[1] >> 1;
        target.Boosts[3] = -source.SourceEnemyStats[2] >> 1;
        target.RefreshStats();
        state.GetTechniqueScheduler().EnqueueFinalWeaknessEnd();
    }

    /// <summary>Releases a reservation before it has been handed to a hit.</summary>
    private void ReleaseRestoration()
    {
        if (_restorationReservation is not null)
        {
            state.GetTechniqueScheduler().EndFinalCommit(_restorationReservation);
            _restorationReservation = null;
        }
    }
}
