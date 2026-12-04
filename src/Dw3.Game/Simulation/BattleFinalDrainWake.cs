namespace Dw3Production.Simulation;

/// <summary>Resolves the source wake boundary for a deferred drain.</summary>
internal static class BattleFinalDrainWake
{
    /// <summary>Builds a page only for an applied wake.</summary>
    /// <param name="woke">Whether the status ended.</param>
    /// <param name="target">Fighter whose name is shown.</param>
    /// <returns>Wake page, if any.</returns>
    internal static BattleActionResultPage? Page(bool woke, int target) =>
        woke ? new BattleActionResultPage("wokeUp", BattleSide.Player, target, []) : null;

    /// <summary>Rolls and applies the wake event before its result page.</summary>
    /// <param name="state">Battle owning the status event.</param>
    /// <param name="target">Target of the hit.</param>
    /// <param name="slot">Target's original slot.</param>
    /// <param name="wasAsleep">Whether the target was asleep at action start.</param>
    /// <param name="damage">Applied damage.</param>
    /// <param name="rng">Action's random stream.</param>
    /// <returns>Whether a wake page must be shown.</returns>
    /// <param name="stamp">Expected state before wake.</param>
    internal static (bool Woke, bool Failed) Apply(BattleState state, BattleFighter target, int slot, bool wasAsleep, int damage, IBattleRng rng, BattleFinalDrainStamp? stamp)
    {
        if (stamp?.Matches(state) != true)
        {
            return (false, true);
        }

        try
        {
            if (!wasAsleep || (target.Flags & FighterFlags.Asleep) == 0 || !BattleControlStatusRules.WakesFromHit(target, damage, rng))
            {
                return (false, false);
            }

            target.Flags &= ~FighterFlags.Asleep;
            target.Sleep = 0;
            state.GetTechniqueScheduler().RemoveControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, slot);
            return (true, false);
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or IOException or ArgumentException or OverflowException)
        {
            Console.Error.WriteLine($"final-action-commit-failed: {error}");
            return (false, true);
        }
    }
}
