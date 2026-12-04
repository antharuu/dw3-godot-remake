namespace Dw3Production.Simulation;

/// <summary>Holds a final encounter's second-fighter replacement across its entrance.</summary>
/// <param name="state">Battle whose final enemy is being replaced.</param>
public sealed class BattleFinalTransition(BattleState state)
{
    private bool _secondPending;
    private bool _lastPending;
    private int _oneHpPhase;

    /// <summary>Gets the damage displayed after the special action completes.</summary>
    public int OneHpDamage { get; private set; }

    /// <summary>Gets the technique announced for the current special enemy turn.</summary>
    public int OneHpTechniqueId { get; private set; }

    /// <summary>Consumes a selected enemy turn in the second final phase.</summary>
    /// <returns>Whether a special turn was started.</returns>
    public bool BeginOneHpTurn()
    {
        if (_secondPending || _oneHpPhase != 0 || state.Kind != 5 || state.ActiveEnemyFighter is not { } enemy
            || state.ActivePlayerFighter is null || !state.BeginEnemyTurn())
        {
            return false;
        }

        OneHpTechniqueId = enemy.Techs[1];
        _oneHpPhase = 1;
        return true;
    }

    /// <summary>Applies the special damage only after the presentation acknowledges script completion.</summary>
    /// <returns>Whether the script was awaiting acknowledgement.</returns>
    public bool CompleteOneHpScript()
    {
        if (_oneHpPhase != 1 || state.ActivePlayerFighter is not { } player)
        {
            return false;
        }

        OneHpDamage = player.Hp - 1;
        player.Hp = 1;
        _oneHpPhase = 2;
        return true;
    }

    /// <summary>Schedules the next enemy turn and final entrance after the damage message closes.</summary>
    /// <param name="rng">Shared battle random stream.</param>
    /// <returns>Whether the message was awaiting acknowledgement.</returns>
    public bool CompleteOneHpMessage(IBattleRng rng)
    {
        if (_oneHpPhase != 2)
        {
            return false;
        }

        state.AdvanceEnemyTurn(rng);
        state.GetTechniqueScheduler().EnqueuePriority(BattleScheduledEventKind.FinalLastEntrance, BattleSide.Enemy, 1);
        _oneHpPhase = 0;
        return true;
    }

    /// <summary>Starts the third enemy's entrance when its priority event is selected.</summary>
    /// <returns>Whether that event was consumed.</returns>
    public bool BeginLast()
    {
        BattleTurnScheduler scheduler = state.GetTechniqueScheduler();
        if (_lastPending || _oneHpPhase != 0 || state.Kind != 5 || state.Enemies[2] is null
            || scheduler.Count == 0 || scheduler.NextKind != BattleScheduledEventKind.FinalLastEntrance)
        {
            return false;
        }

        _ = scheduler.PopNext();
        state.Kind = 6;
        _lastPending = true;
        return true;
    }

    /// <summary>Moves the third enemy into its active slot after its entrance finishes.</summary>
    /// <returns>Whether a pending entrance was completed.</returns>
    public bool CompleteLast()
    {
        if (!_lastPending)
        {
            return false;
        }

        state.Enemies[0] = state.Enemies[2];
        state.Enemies[2] = null;
        state.ActiveEnemy = 0;
        _lastPending = false;
        return true;
    }

    /// <summary>Begins the second enemy's entrance while retaining the outgoing roster.</summary>
    /// <returns>Whether the selected final-enemy knockout was consumed.</returns>
    public bool BeginSecond()
    {
        BattleTurnScheduler scheduler = state.GetTechniqueScheduler();
        if (_secondPending || state.Kind != 4 || state.ActiveEnemy != 0 || state.Enemies[0] is not { IsKnockedOut: true }
            || state.Enemies[1] is not { IsKnockedOut: false } || scheduler.Count == 0
            || scheduler.NextKind != BattleScheduledEventKind.KnockOut || scheduler.PeekNextTurnSide() != BattleSide.Enemy)
        {
            return false;
        }

        _ = scheduler.PopNext();
        state.Kind = 5;
        _secondPending = true;
        return true;
    }

    /// <summary>Commits the replacement after its entrance finishes.</summary>
    /// <returns>Whether a pending entrance was completed.</returns>
    public bool CompleteSecond()
    {
        if (!_secondPending)
        {
            return false;
        }

        state.Enemies[0] = state.Enemies[1];
        state.Enemies[1] = null;
        state.ActiveEnemy = 0;
        state.GetTechniqueScheduler().ExpeditePendingTurn(BattleSide.Enemy);
        _secondPending = false;
        return true;
    }
}
