namespace Dw3Production.Simulation;

/// <summary>Stable identity and outcome-relevant state of one roster slot.</summary>
/// <param name="Fighter">Fighter reference, or null.</param>
/// <param name="Id">Form identity.</param>
/// <param name="Hp">Current health.</param>
/// <param name="Temporary">Whether a Blast form needs cancellation.</param>
internal sealed record BattleRosterSlotStamp(BattleFighter? Fighter, int Id, int Hp, bool Temporary)
{
    /// <summary>Captures the fields read by outcome and KO cleanup.</summary>
    /// <param name="fighter">Fighter at this physical slot.</param>
    /// <returns>Detached slot stamp.</returns>
    internal static BattleRosterSlotStamp Capture(BattleFighter? fighter) =>
        new(fighter, fighter?.Id ?? 0, fighter?.Hp ?? 0, fighter?.Temporary ?? false);

    /// <summary>Compares reference, identity, HP and temporary form.</summary>
    /// <param name="fighter">Current fighter at the same slot.</param>
    /// <returns>Whether the slot has not changed.</returns>
    internal bool Matches(BattleFighter? fighter) => ReferenceEquals(Fighter, fighter)
        && Id == (fighter?.Id ?? 0) && Hp == (fighter?.Hp ?? 0) && Temporary == (fighter?.Temporary ?? false);
}
