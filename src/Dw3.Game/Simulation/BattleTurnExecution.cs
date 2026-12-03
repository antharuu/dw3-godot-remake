namespace Dw3Production.Simulation;

/// <summary>Tracks a turn consumed before action resolution until its cadence is rearmed.</summary>
/// <param name="scheduler">Scheduler that owns physical turn slots.</param>
internal sealed class BattleTurnExecution(BattleTurnScheduler scheduler)
{
    private BattleTurnLease? _consumed;

    /// <summary>Consumes the selected side's next physical turn when it is due.</summary>
    /// <param name="side">Executing side.</param>
    /// <param name="fighterSlot">Executing fighter's stable slot.</param>
    /// <returns>Whether the executing side owns the next selected turn.</returns>
    public bool Begin(BattleSide side, int fighterSlot)
    {
        if (_consumed is not null)
        {
            return false;
        }

        _consumed = scheduler.CaptureNextTurn(side, fighterSlot);
        if (_consumed is not { } turn)
        {
            return false;
        }

        scheduler.ConsumeCapturedTurn(turn);
        return true;
    }

    /// <summary>Completes a preconsumed turn, or follows the legacy path when none was captured.</summary>
    /// <param name="side">Side whose cadence is being rearmed.</param>
    public void Complete(BattleSide side)
    {
        if (_consumed is { } turn && turn.Side == side)
        {
            _consumed = null;
            return;
        }

        if (scheduler.Count > 0 && scheduler.NextKind == BattleTurnSchedulerRules.TurnKind(side))
        {
            _ = scheduler.PopNext();
            return;
        }

        scheduler.DiscardPendingTurn(side);
    }
}
