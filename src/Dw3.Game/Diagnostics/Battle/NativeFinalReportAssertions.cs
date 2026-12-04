using Dw3Production.Diagnostics.Field;
using Dw3Production.Session;
using Dw3Production.Simulation;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Observes the real Host report, staged reward and battle teardown with synthetic Cross edges.</summary>
internal static class NativeFinalReportAssertions
{
    /// <summary>Runs the report through its actual host callback until the host leaves battle mode.</summary>
    /// <param name="host">Native production host.</param>
    /// <param name="session">Session receiving the packed encounter reward.</param>
    /// <param name="initialExp">Partner experience before the battle.</param>
    internal static void Complete(GameHost host, PlayerSession session, int initialExp)
    {
        IBattleTickHost tick = host;
        tick.BeginFightReport();
        bool expShown = false;
        bool messageShown = false;
        for (int frame = 0; frame < 10000 && !host.ReturnedFromFinalBattleForProof; frame++)
        {
            var view = host.FinalReportViewForProof;
            expShown |= view?.HeaderExp > 0;
            messageShown |= view?.Message is not null;
            host.TickFinalReportForProof();
        }

        int finalExp = session.Partners[0]?.Growth?.Exp ?? throw new InvalidOperationException("growth unavailable after report");
        ProbeRequirement.Require(expShown && messageShown, "report did not expose the experience and message views");
        ProbeRequirement.Require(finalExp > initialExp, "experience was not credited to the session");
        ProbeRequirement.Require(host.ReturnedFromFinalBattleForProof, "host did not exit battle mode");
        GD.Print($"NATIVE_FINAL_REPORT exp_before={initialExp} exp_after={finalExp} exp_ui={expShown} message_ui={messageShown} returned=True inputs=synthetic");
    }
}
