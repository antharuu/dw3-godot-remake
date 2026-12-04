namespace Dw3Production.Simulation;

/// <summary>Freezes the dependencies of a drain action across result pages.</summary>
internal sealed class BattleFinalDrainStamp
{
    private readonly BattleState _state;
    private readonly BattleFighter _attacker;
    private readonly BattleFighter _target;
    private readonly BattleRosterStamp _roster;
    private readonly BattleBlastStamp _blast;
    private readonly BattleQueueStamp _queue;
    private readonly object? _reservation;
    private readonly int _playerSlot;
    private readonly int _enemySlot;
    private readonly int _attackerMax;
    private readonly int _attackerFlags;
    private readonly int _targetMax;
    private readonly int _targetFlags;
    private readonly int _sleep;
    private readonly int _gauge;
    private readonly int _defense;

    /// <summary>Initializes a new instance of the <see cref="BattleFinalDrainStamp"/> class.</summary>
    /// <param name="state">Battle to capture.</param>
    /// <param name="reservation">Owned event reservation.</param>
    internal BattleFinalDrainStamp(BattleState state, object? reservation)
    {
        _state = state;
        _reservation = reservation;
        _attacker = state.ActiveEnemyFighter ?? throw new InvalidOperationException("final-drain-attacker-unavailable");
        _target = state.ActivePlayerFighter ?? throw new InvalidOperationException("final-drain-target-unavailable");
        _playerSlot = state.ActivePlayer;
        _enemySlot = state.ActiveEnemy;
        _roster = new BattleRosterStamp(state);
        _blast = new BattleBlastStamp(_target);
        _queue = state.GetTechniqueScheduler().CaptureStamp();
        _attackerMax = _attacker.MaxHp;
        _attackerFlags = _attacker.Flags;
        _targetMax = _target.MaxHp;
        _targetFlags = _target.Flags;
        _sleep = _target.Sleep;
        _gauge = _target.BlastGauge;
        _defense = _target.Stats.Stats[BattleStat.Defense];
    }

    /// <summary>Captures dependencies for a deferred action when required.</summary>
    /// <param name="required">Whether a tail remains pending.</param>
    /// <param name="state">Current battle.</param>
    /// <param name="reservation">Owned event reservation.</param>
    /// <returns>Snapshot, or null when no tail remains.</returns>
    internal static BattleFinalDrainStamp? CaptureIf(bool required, BattleState state, object? reservation) =>
        required ? new BattleFinalDrainStamp(state, reservation) : null;

    /// <summary>Checks identities, resources, status and queue before the next mutation.</summary>
    /// <param name="state">Current battle.</param>
    /// <returns>Whether all captured dependencies still match.</returns>
    internal bool Matches(BattleState state)
    {
        var queue = state.GetTechniqueScheduler();
        return ReferenceEquals(state, _state) && state.Outcome == BattleOutcome.None
            && state.ActivePlayer == _playerSlot && state.ActiveEnemy == _enemySlot
            && ReferenceEquals(state.ActivePlayerFighter, _target) && ReferenceEquals(state.ActiveEnemyFighter, _attacker)
            && _roster.Matches(state) && _blast.Matches(_target) && queue.MatchesStamp(_queue)
            && (_reservation is null || queue.OwnsFinalReservation(_reservation))
            && _attacker.MaxHp == _attackerMax && _attacker.Flags == _attackerFlags
            && _target.MaxHp == _targetMax && _target.Flags == _targetFlags
            && _target.Sleep == _sleep && _target.BlastGauge == _gauge
            && _target.Stats.Stats[BattleStat.Defense] == _defense;
    }
}
