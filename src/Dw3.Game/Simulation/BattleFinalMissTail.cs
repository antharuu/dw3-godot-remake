namespace Dw3Production.Simulation;

/// <summary>Decides the separate final enemy miss and hit tail paths.</summary>
internal static class BattleFinalMissTail
{
    /// <summary>Returns damage used by the source gauge path.</summary>
    /// <param name="retaliation">Whether this is the distinct retaliation.</param>
    /// <param name="landed">Whether the hit landed.</param>
    /// <param name="calculated">Frozen formula result.</param>
    /// <param name="applied">Damage actually applied.</param>
    /// <returns>Damage used for the gauge.</returns>
    internal static int GaugeDamage(bool retaliation, bool landed, int calculated, int applied) =>
        !retaliation && !landed ? calculated : applied;

    /// <summary>Determines whether the gauge must wait for result pages.</summary>
    /// <param name="retaliation">Whether this is the distinct retaliation.</param>
    /// <param name="hit">Frozen hit event.</param>
    /// <returns>Whether completion requires a deferred tail.</returns>
    internal static bool Deferred(bool retaliation, BattleHitEvent hit) =>
        (hit.Effect is BattleTechniqueEffect.Drain or BattleTechniqueEffect.LowerAttack && hit.Landed && !hit.TargetDefeated) || (!retaliation && !hit.Landed);

    /// <summary>Checks whether the tail can charge the gauge.</summary>
    /// <param name="retaliation">Whether this is the distinct retaliation.</param>
    /// <param name="hit">Frozen hit event.</param>
    /// <param name="asleep">Whether the target remains asleep.</param>
    /// <returns>Whether to run the gauge path.</returns>
    internal static bool Charge(bool retaliation, BattleHitEvent hit, bool asleep) =>
        !hit.TargetDefeated && ((!retaliation && !hit.Landed) || (hit.Landed && (retaliation || !asleep)));
}
