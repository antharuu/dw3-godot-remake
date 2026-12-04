namespace Dw3Production.Simulation;

/// <summary>Tracks the source final enemy's weakness lifecycle without dispatching events or changing fighters.</summary>
public sealed class BattleFinalWeaknessCounter
{
    private int _damagingActions;

    /// <summary>Gets a value indicating whether the final enemy is still in its weakness lifecycle.</summary>
    public bool Weakened { get; private set; }

    /// <summary>Gets a value indicating whether the weakness expiry has not yet been dispatched.</summary>
    public bool ExpiryPending { get; private set; }

    /// <summary>Counts one resolved offensive action and indicates when weakness must begin.</summary>
    /// <param name="battleKind">Current battle mode.</param>
    /// <param name="attacker">Side that owns the action.</param>
    /// <param name="damage">Signed aggregate action damage as used by the source script.</param>
    /// <returns>Whether this action triggers a new weakness.</returns>
    public bool RecordAttack(int battleKind, BattleSide attacker, int damage)
    {
        if (battleKind != 6 || attacker != BattleSide.Player || Weakened || damage == 0)
        {
            return false;
        }

        _damagingActions++;
        if (_damagingActions < 3)
        {
            return false;
        }

        Weakened = true;
        ExpiryPending = true;
        return true;
    }

    /// <summary>Marks expiry dispatch; the weak flag persists until the restoring attack starts.</summary>
    /// <returns>Whether an expiry was pending.</returns>
    public bool ExpiryDispatched()
    {
        if (!Weakened || !ExpiryPending)
        {
            return false;
        }

        ExpiryPending = false;
        return true;
    }

    /// <summary>Resets the lifecycle when the special restoring enemy attack begins after expiry.</summary>
    /// <returns>Whether the restoration was ready to start.</returns>
    public bool RestoringAttackStarted()
    {
        if (!Weakened || ExpiryPending)
        {
            return false;
        }

        Weakened = false;
        _damagingActions = 0;
        return true;
    }
}
