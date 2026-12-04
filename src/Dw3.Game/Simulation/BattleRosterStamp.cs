namespace Dw3Production.Simulation;

/// <summary>Outcome-sensitive roster identities and fighter state.</summary>
internal sealed class BattleRosterStamp
{
    private readonly BattleRosterSlotStamp[] _players;
    private readonly BattleRosterSlotStamp[] _enemies;

    /// <summary>Initializes a new instance of the <see cref="BattleRosterStamp"/> class.</summary>
    /// <param name="state">Battle whose rosters are frozen.</param>
    internal BattleRosterStamp(BattleState state)
    {
        _players = [.. state.Players.Select(BattleRosterSlotStamp.Capture)];
        _enemies = [.. state.Enemies.Select(BattleRosterSlotStamp.Capture)];
    }

    /// <summary>Tests both rosters without modifying fighter state.</summary>
    /// <param name="state">Battle to check.</param>
    /// <returns>Whether all physical slots remain equal.</returns>
    internal bool Matches(BattleState state) =>
        !state.Players.Any(fighter => fighter is { Temporary: true, IsKnockedOut: true })
        && MatchesSide(_players, state.Players) && MatchesSide(_enemies, state.Enemies);

    /// <summary>Compares every slot on one side.</summary>
    /// <param name="stamps">Prepared slot states.</param>
    /// <param name="fighters">Current fighter slots.</param>
    /// <returns>Whether slots and count match.</returns>
    private static bool MatchesSide(BattleRosterSlotStamp[] stamps, BattleFighter?[] fighters) =>
        stamps.Length == fighters.Length && stamps.Select((stamp, index) => stamp.Matches(fighters[index])).All(match => match);
}
