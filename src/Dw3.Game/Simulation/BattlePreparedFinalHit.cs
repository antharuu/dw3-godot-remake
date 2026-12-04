namespace Dw3Production.Simulation;

/// <summary>One frozen final-restoration hit and its deferred mutations.</summary>
internal sealed class BattlePreparedFinalHit
{
    private readonly BattleState _state;
    private readonly BattleFighter _attacker;
    private readonly BattleFighter _target;
    private readonly BattleHitResult _hit;
    private readonly TechData _technique;
    private readonly IBattleRng _rng;
    private readonly BattleRosterStamp _roster;
    private readonly BattleBlastStamp _blast;
    private readonly int _playerSlot;
    private readonly int _enemySlot;
    private readonly int _attackerId;
    private readonly int _targetId;
    private readonly int _maxHp;
    private readonly bool _temporary;
    private readonly int _hp;
    private readonly int _flags;
    private readonly int _sleep;
    private readonly int _gauge;
    private readonly int? _drain;

    private readonly bool _suppressKnockout;
    private readonly bool _retaliation;
    private readonly object? _reservation;
    private BattleActionResultPage? _drainPage;
    private BattleActionResultPage? _wakePage;
    private bool _wakeResolved;
    private BattleFinalDrainStamp? _drainStamp;
    private BattleQueueStamp _queue;
    private bool _capacityBlocked;
    private bool _committed;
    private bool _faulted;
    private bool _deferredTail;
    private int _committedDamage;

    /// <summary>Initializes a new instance of the <see cref="BattlePreparedFinalHit"/> class.</summary>
    /// <param name="state">Battle whose identity is retained.</param>
    /// <param name="technique">Selected technique.</param>
    /// <param name="rng">Action's shared random stream.</param>
    /// <param name="suppressKnockout">Whether the triggering script suppresses knockout insertion.</param>
    /// <param name="reservation">Exclusive final-reaction emergency slot, when applicable.</param>
    /// <param name="retaliation">Whether this is the distinct special retaliation path.</param>
    internal BattlePreparedFinalHit(BattleState state, TechData technique, IBattleRng rng, bool suppressKnockout = false, object? reservation = null, bool retaliation = false)
    {
        _reservation = reservation;
        _retaliation = retaliation;
        _suppressKnockout = suppressKnockout;
        _state = state;
        _attacker = state.ActiveEnemyFighter ?? throw new InvalidOperationException("final-enemy-unavailable");
        _target = state.ActivePlayerFighter ?? throw new InvalidOperationException("final-player-unavailable");
        _playerSlot = state.ActivePlayer;
        _enemySlot = state.ActiveEnemy;
        _attackerId = _attacker.Id;
        _targetId = _target.Id;
        _maxHp = _target.MaxHp;
        _temporary = _target.Temporary;
        _hp = _target.Hp;
        _flags = _target.Flags;
        _sleep = _target.Sleep;
        _gauge = _target.BlastGauge;
        _rng = rng;
        _queue = state.GetTechniqueScheduler().CaptureStamp();
        _roster = new BattleRosterStamp(state);
        _blast = new BattleBlastStamp(_target);
        _technique = new TechData { Effect = technique.Effect, EffectPower = technique.EffectPower, Script = technique.Script, HitCount = technique.HitCount };
        var attacker = _attacker.CalculationView();
        var target = _target.CalculationView();
        var calculated = BattleFinalCriticalResolver.For(state, technique, rng).Technique(technique, attacker, target, enemyAttacker: true);
        var marked = BattleFinalParalysisDecision.Mark(technique, calculated, attacker, target, rng);
        _hit = BattleFinalKnockOutDecision.Mark(technique, marked, attacker, target, rng);
        BattleFinalAttackLowering.Apply(state, technique, _hit, rng, reservation);
        _queue = state.GetTechniqueScheduler().CaptureStamp();
        _drain = BattleFinalDrainDecision.Calculate(technique, _hit, attacker, rng);
        int damage = _hit.Landed && !_hit.KnockOut ? Math.Min(_hit.Damage, _hp) : 0;
        Hit = new BattleHitEvent(BattleSide.Enemy, 0, _hit.Landed, damage, technique.Effect, false)
        {
            TargetDefeated = _hit.Landed && (_hit.KnockOut || damage == _hp),
            KnockOutApplied = _hit.KnockOut,
            FormulaDamage = _hit.Landed ? _hit.Damage : 0,
            StatusStrength = _hit.StatusStrength,
        };
    }

    /// <summary>Gets a value indicating whether the decision was committed.</summary>
    internal bool IsCommitted => _committed;

    /// <summary>Gets a value indicating whether application failed after mutation may have started.</summary>
    internal bool IsFaulted => _faulted;

    /// <summary>Gets the frozen result for playback.</summary>
    internal BattleHitEvent Hit { get; }

    /// <summary>Applies this decision once if the original battle and fighters still match.</summary>
    /// <param name="state">Current flow state.</param>
    /// <returns>Whether the decision is committed or had already been committed.</returns>
    internal bool Commit(BattleState state)
    {
        if (_committed)
        {
            return true;
        }

        if (_faulted || !Matches(state) || !state.GetTechniqueScheduler().MatchesStamp(_queue))
        {
            return false;
        }

        if (RequiresUnavailableSlot(state))
        {
            _capacityBlocked = true;
            return false;
        }

        var scheduler = state.GetTechniqueScheduler();
        if (_reservation is not null)
        {
            scheduler.BeginFinalCommit(_reservation);
        }

        try
        {
            _attacker.RefreshStats();
            _target.RefreshStats();
            int damage = state.ResolvePreparedFinalHit(_technique, _target, _hit, _suppressKnockout);
            _committedDamage = BattleFinalMissTail.GaugeDamage(_retaliation, Hit.Landed, _hit.Damage, damage);

            if (Hit.Landed && !Hit.TargetDefeated && Hit.Effect is BattleTechniqueEffect.Poison or BattleTechniqueEffect.Paralysis or BattleTechniqueEffect.Confusion or BattleTechniqueEffect.Sleep)
            {
                state.ApplyPreparedFinalStatus(Hit, _rng);
            }

            _deferredTail = BattleFinalMissTail.Deferred(_retaliation, Hit);
            if (!_deferredTail)
            {
                ApplyTail(state, damage);
            }

            _committed = true;
            _drainStamp = BattleFinalDrainStamp.CaptureIf(_deferredTail, state, _reservation);

            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or IOException or ArgumentException or OverflowException)
        {
            _faulted = true;
            Console.Error.WriteLine($"final-action-commit-failed: {error}");
            return false;
        }
        finally
        {
            scheduler.CloseFinalCommit(_reservation, _committed && _deferredTail);
        }
    }

    /// <summary>Revalidates a capacity-blocked hit after one explicitly removed queue entry.</summary>
    /// <param name="state">Battle whose state must still match.</param>
    /// <returns>Whether a retry can safely use the original frozen hit.</returns>
    internal bool TryResumeAfterCapacityReleased(BattleState state)
    {
        if (!_capacityBlocked || _committed || !Matches(state))
        {
            return false;
        }

        BattleQueueStamp current = state.GetTechniqueScheduler().CaptureStamp();
        if (!_queue.IsSingleRemoval(current))
        {
            return false;
        }

        _queue = current;
        _capacityBlocked = false;
        return true;
    }

    /// <summary>Applies the frozen drain once after the damage page is closed.</summary>
    /// <returns>The healing page, or null when no event was marked.</returns>
    internal BattleActionResultPage? ApplyDrainEvent()
    {
        if (_drainPage is not null)
        {
            return _drainPage;
        }

        if (_committed && !_retaliation && Hit.Landed && !Hit.TargetDefeated
            && Hit.Effect == BattleTechniqueEffect.LowerAttack && _technique.EffectPower != 0)
        {
            _drainPage = new BattleActionResultPage("lowerAttack", BattleSide.Player, _targetId, []);
            return _drainPage;
        }

        if (!_committed || Hit.TargetDefeated || _drain is not int amount)
        {
            return null;
        }

        if (_drainStamp?.Matches(_state) != true)
        {
            _faulted = true;
            return null;
        }

        int recovered = Math.Min(amount, _attacker.MaxHp - _attacker.Hp);
        _attacker.Hp += recovered;
        _drainPage = new BattleActionResultPage("drainHp", BattleSide.Enemy, _attackerId, [recovered]);
        _drainStamp = new BattleFinalDrainStamp(_state, _reservation);
        return _drainPage;
    }

    /// <summary>Runs the deferred wake boundary once and returns its page when needed.</summary>
    /// <returns>Wake result page, or null if no wake occurred.</returns>
    internal BattleActionResultPage? BeginDrainWake()
    {
        if (_wakeResolved || !_deferredTail || !Hit.Landed || _faulted)
        {
            return _wakePage;
        }

        _wakeResolved = true;
        var result = BattleFinalDrainWake.Apply(_state, _target, _playerSlot, (_flags & FighterFlags.Asleep) != 0, _committedDamage, _rng, _drainStamp);
        _faulted = result.Failed;
        _wakePage = BattleFinalDrainWake.Page(result.Woke, _targetId);
        _drainStamp = new BattleFinalDrainStamp(_state, _reservation);
        return _wakePage;
    }

    /// <summary>Applies deferred Blast once after the drain and wake pages have closed.</summary>
    /// <returns>Whether the tail completed safely.</returns>
    internal bool FinishDrainTail()
    {
        if (_faulted)
        {
            return false;
        }

        if (!_deferredTail)
        {
            return true;
        }

        if (_drainStamp?.Matches(_state) != true)
        {
            _faulted = true;
            return false;
        }

        var scheduler = _state.GetTechniqueScheduler();
        try
        {
            if (_reservation is not null)
            {
                scheduler.BeginFinalCommit(_reservation);
            }

            _deferredTail = false;
            if (ShouldChargeBlast())
            {
                _state.TickBlastGauge(_committedDamage, _rng);
            }

            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or IOException or ArgumentException or OverflowException)
        {
            _faulted = true;
            Console.Error.WriteLine($"final-action-commit-failed: {error}");
            return false;
        }
        finally
        {
            if (_reservation is not null)
            {
                scheduler.EndFinalCommit(_reservation);
            }
        }
    }

    /// <summary>Applies the wake decision followed by Blast charge.</summary>
    /// <param name="state">Battle owning the events.</param>
    /// <param name="damage">Committed damage.</param>
    private void ApplyTail(BattleState state, int damage)
    {
        if (ShouldWake(damage))
        {
            _target.Flags &= ~FighterFlags.Asleep;
            _target.Sleep = 0;
            state.GetTechniqueScheduler().RemoveControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, _playerSlot);
        }

        if (ShouldChargeBlast())
        {
            state.TickBlastGauge(damage, _rng);
        }
    }

    /// <summary>Checks whether the target receives Blast charge after this final action.</summary>
    /// <returns>Whether the action is nonlethal and its path allows charging.</returns>
    private bool ShouldChargeBlast() => BattleFinalMissTail.Charge(_retaliation, Hit, (_target.Flags & FighterFlags.Asleep) != 0);

    /// <summary>Resolves wake after status application for a nonlethal final hit.</summary>
    /// <param name="damage">Committed damage.</param>
    /// <returns>Whether sleep should end.</returns>
    private bool ShouldWake(int damage) => !_retaliation && Hit.Landed && !Hit.TargetDefeated
        && (_flags & FighterFlags.Asleep) != 0 && BattleControlStatusRules.WakesFromHit(_target, damage, _rng);

    /// <summary>Conservatively refuses KO or Blast when the queue has no free slot.</summary>
    /// <param name="state">Battle owning the event queue.</param>
    /// <returns>Whether committing could lose a required event.</returns>
    private bool RequiresUnavailableSlot(BattleState state)
    {
        if (!Hit.Landed || _reservation is not null || state.GetTechniqueScheduler().HasFreeSlot)
        {
            return false;
        }

        if (Hit.TargetDefeated && !_suppressKnockout)
        {
            return true;
        }

        if (!_retaliation && Hit.Landed && !Hit.TargetDefeated && Hit.Effect is not (BattleTechniqueEffect.Poison or BattleTechniqueEffect.Paralysis or BattleTechniqueEffect.Confusion or BattleTechniqueEffect.Sleep)
            && (_flags & FighterFlags.Asleep) != 0
            && _queue.Events.Any(item => item is { Kind: BattleScheduledEventKind.SleepEnd, Side: BattleSide.Player } scheduled
            && scheduled.FighterSlot == _playerSlot))
        {
            return false;
        }

        int gain = BattleBlastGaugeRules.ComputeGain(Hit.Damage, _target.MaxHp, _target.Blast?.Accessories);
        return !_target.Temporary && _target.Blast is not null
            && BattleBlastGaugeRules.IsTriggered(_target.BlastGauge, BattleBlastGaugeRules.ClampGauge(_target.BlastGauge + gain));
    }

    /// <summary>Checks stable state needed for applying the prepared decision.</summary>
    /// <param name="state">Current state.</param>
    /// <returns>Whether the intended fighters and target state remain unchanged.</returns>
    private bool Matches(BattleState state) => ReferenceEquals(state, _state)
        && state.ActivePlayer == _playerSlot && state.ActiveEnemy == _enemySlot
        && ReferenceEquals(state.ActivePlayerFighter, _target) && ReferenceEquals(state.ActiveEnemyFighter, _attacker)
        && _attacker.Id == _attackerId && _target.Id == _targetId && _target.MaxHp == _maxHp && _target.Temporary == _temporary
        && state.Outcome == BattleOutcome.None && _roster.Matches(state) && _blast.Matches(_target)
        && _target.Hp == _hp && _target.Flags == _flags && _target.Sleep == _sleep && _target.BlastGauge == _gauge;
}
