using Dw3Production.Diagnostics.Field;
using Dw3Production.Presentation;
using Dw3Production.Simulation;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Asserts production host view and roster boundaries during a final entrance.</summary>
internal static class NativeFinalEntranceAssertions
{
    /// <summary>Resolves and plays an actual lethal action through the production Host runner.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Final encounter flow.</param>
    /// <param name="rng">Deterministic simulation stream.</param>
    public static void CompleteLethalAction(GameHost host, BattleFlowController flow, IBattleRng rng)
    {
        host.SetFinalConfirmForProof(() => null);
        ProbeRequirement.Require(flow.Choose(BattleCommand.Attack, 0, rng), "fixture attack refused");
        ProbeRequirement.Require(flow.State.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Player && hit.Landed && hit.TargetDefeated), "fixture did not resolve lethal hit");
        ProbeRequirement.Require(flow.Phase == BattleFlowPhase.ActionSequence, "fixture action sequence not started");
        IBattleTickHost tick = host;
        for (int i = 0; i < 1600 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            tick.TickActionSequence();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.KnockoutMessage, "lethal action did not finish through host");
        ProbeRequirement.Require(flow.State.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Player && hit.TargetDefeated), "previous action lost its resolved hit");
    }

    /// <summary>Checks the special message is rendered and waits for a real host confirmation boundary.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Pending special knockout.</param>
    public static void CompleteKnockoutMessage(GameHost host, BattleFlowController flow)
    {
        bool confirm = false;
        host.SetFinalConfirmForProof(() => confirm);
        IBattleTickHost tick = host;
        for (int i = 0; i < 20; i++)
        {
            tick.TickActorTransition();
        }

        BattleView view = host.FinalViewForProof() ?? throw new InvalidOperationException("host view missing");
        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.KnockoutMessage && view.MessageVisible && view.MessageArrow, "special message not waiting in host view");
        ProbeRequirement.Require(view.MessageText?.Debug.Contains("entry=139", StringComparison.Ordinal) == true, "wrong special message");
        confirm = true;
        tick.TickActorTransition();
        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.SecondEntrance, "host failed to acknowledge confirmed message");
    }

    /// <summary>Requires the one-HP technique announcement to wait for host confirmation.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Pending second-phase turn.</param>
    public static void CompleteOneHpAnnouncement(GameHost host, BattleFlowController flow)
    {
        bool confirm = false;
        host.SetFinalConfirmForProof(() => confirm);
        IBattleTickHost tick = host;
        for (int i = 0; i < 30; i++)
        {
            tick.TickActorTransition();
        }

        BattleView view = host.FinalViewForProof() ?? throw new InvalidOperationException("host view missing");
        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.OneHpAnnouncement && view.MessageVisible && view.MessageArrow, "one-HP announcement missing from host");
        confirm = true;
        tick.TickActorTransition();
        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.OneHpScript, "one-HP announcement not acknowledged");
    }

    /// <summary>Requires the host to finish a real one-HP technique script before applying damage.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Pending action.</param>
    public static void CompleteOneHpScript(GameHost host, BattleFlowController flow)
    {
        IBattleTickHost tick = host;
        int originalHp = flow.State.ActivePlayerFighter?.Hp ?? 0;
        for (int i = 0; i < 1200 && flow.FinalPresentation == BattleFinalPresentation.OneHpScript; i++)
        {
            tick.TickActorTransition();
            host.PresentFinalForProof();
            if (flow.FinalPresentation == BattleFinalPresentation.OneHpScript)
            {
                ProbeRequirement.Require(flow.State.ActivePlayerFighter?.Hp == originalHp, "one-HP applied before script completion");
            }
        }

        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.OneHpDamage && flow.State.ActivePlayerFighter?.Hp == 1, "host did not finish one-HP script");
    }

    /// <summary>Requires the actual damage message and confirmation before the final entrance.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Pending damage boundary.</param>
    public static void CompleteOneHpDamage(GameHost host, BattleFlowController flow)
    {
        bool confirm = false;
        host.SetFinalConfirmForProof(() => confirm);
        IBattleTickHost tick = host;
        for (int i = 0; i < 30; i++)
        {
            tick.TickActorTransition();
        }

        BattleView view = host.FinalViewForProof() ?? throw new InvalidOperationException("host view missing");
        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.OneHpDamage && view.MessageVisible && view.MessageArrow, "one-HP damage message not awaiting confirmation");
        var line = view.MessageText?.Second ?? throw new InvalidOperationException("damage second line missing");
        ProbeRequirement.Require(line.Debug.Contains("message=damage", StringComparison.Ordinal), "wrong damage message");
        ProbeRequirement.Require(line.Substitutions.Count == 1 && line.Substitutions[0].Select(token => token.Code).SequenceEqual([13, 13]), "wrong one-HP damage amount");
        confirm = true;
        tick.TickActorTransition();
        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.LastEntrance, "damage confirmation did not trigger final entrance");
    }

    /// <summary>Drives the real host callback, checking the visible slot before and after the physical swap.</summary>
    /// <param name="host">Native production host.</param>
    /// <param name="flow">Pending final flow.</param>
    /// <param name="slot">Incoming enemy slot.</param>
    /// <param name="cancel">Whether to cancel immediately after the physical swap.</param>
    /// <returns>Whether playback reached the swap.</returns>
    public static bool Drive(GameHost host, BattleFlowController flow, int slot, bool cancel)
    {
        BattleFighter outgoing = flow.State.Enemies[0] ?? throw new InvalidOperationException("outgoing missing");
        BattleFighter incoming = flow.State.Enemies[slot] ?? throw new InvalidOperationException("incoming missing");
        bool swapped = false;
        IBattleTickHost tick = host;
        for (int i = 0; i < 500 && flow.FinalEntrance is not null; i++)
        {
            tick.TickActorTransition();
            if (flow.FinalEntrance is null)
            {
                break;
            }

            var runner = host.FinalEntranceForProof ?? throw new InvalidOperationException("host did not start entrance");
            ProbeRequirement.Require(ReferenceEquals(runner.Request.IncomingFighter, incoming), "host lost incoming identity");
            ProbeRequirement.Require(ReferenceEquals(flow.State.Enemies[0], outgoing), "slot zero changed before completion");
            swapped = runner.Swapped;
            RequireView(host, swapped ? incoming.Hp : outgoing.Hp);
            if (cancel && swapped)
            {
                host.CancelFinalEntranceForProof();
                ProbeRequirement.Require(flow.FinalEntrance is not null && ReferenceEquals(flow.State.Enemies[0], outgoing), "cancel acknowledged entrance");
                RequireView(host, outgoing.Hp);
                return true;
            }
        }

        return swapped;
    }

    /// <summary>Asserts the HP selected by the real host's composed view.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="hp">Expected active fighter HP.</param>
    private static void RequireView(GameHost host, int hp)
    {
        BattleView view = host.FinalViewForProof() ?? throw new InvalidOperationException("host view missing");
        var active = view.Enemies.Where(fighter => fighter.Active).ToArray();
        ProbeRequirement.Require(active.Length == 1 && active[0].Hp == hp, "host HUD selected wrong final fighter");
    }
}
