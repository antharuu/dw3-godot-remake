namespace Dw3Production.Simulation;

/// <summary>Handles an accepted non-offensive final action without a playback script.</summary>
internal static class BattleFinalUnscriptedWeakness
{
    /// <summary>Advances only an existing weakness expiry at the completed action boundary.</summary>
    /// <param name="state">Current battle.</param>
    /// <param name="technique">Accepted player technique.</param>
    /// <param name="context">Pending script context, if one exists.</param>
    internal static void Complete(BattleState state, TechData technique, ActionSequenceContext? context)
    {
        if (context is null && state.BattleId == 0x144 && state.Kind == 6
            && technique.Icon is not (BattleConst.TechPhysical or BattleConst.TechMagic))
        {
            state.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        }
    }
}
