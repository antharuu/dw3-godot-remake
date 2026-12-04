using Dw3Production.Conversion;
using Dw3Production.Session;
using Dw3Production.Simulation;

namespace Dw3Production;

/// <summary>Provides synthetic input to the actual report/return path for native diagnostics.</summary>
public partial class GameHost
{
    /// <summary>Gets the actual host's report presentation state, when one is active.</summary>
    internal FightReportView? FinalReportViewForProof => _fightReportController?.View;

    /// <summary>Gets a value indicating whether the host has returned from battle mode.</summary>
    internal bool ReturnedFromFinalBattleForProof => NativeFinalReportState.IsReturned(_battleFlow, _state.BattleActive, _inTitle);

    /// <summary>Installs the same pack-derived reward and growth inputs used at startup.</summary>
    /// <param name="session">Prepared diagnostic session.</param>
    /// <param name="loader">Read-only prepared pack.</param>
    /// <param name="encounter">Encounter table index.</param>
    internal void ConfigureFinalReportProof(PlayerSession session, BattleDataPackLoader loader, int encounter)
    {
        _playerSession = session;
        _rewardsData = loader.LoadRewards();
        _growthTables = GrowthTablesBuilder.Build(_rewardsData.Growth);
        _lastBattleEncounter = encounter;
        _state.BattleActive = true;
    }

    /// <summary>Delivers one synthetic Cross edge to the actual Host report tick.</summary>
    internal void TickFinalReportForProof()
    {
        _input.State.ReleaseAction();
        _input.State.PressAction();
        ((IBattleTickHost)this).TickFightReport();
        _input.State.ReleaseAction();
    }
}
