using Dw3Production.Diagnostics.Field;
using Dw3Production.Simulation;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Exercises full-queue retry through the production Host action runner.</summary>
internal static class NativeFinalCapacityHostProof
{
    /// <summary>Exercises a nonlethal reserved Blast event with real enemy playback.</summary>
    /// <param name="host">Native production host.</param>
    /// <param name="flow">Prepared final-phase battle.</param>
    /// <param name="rng">Seeded production stream.</param>
    /// <param name="action">Fabricated player trigger.</param>
    internal static void DriveBlast(GameHost host, BattleFlowController flow, IBattleRng rng, TechData action)
    {
        host.SetFinalConfirmForProof(() => true);
        ProbeRequirement.Require(flow.Choose(BattleCommand.Technique, action.Id, rng), "Blast trigger refused");
        ProbeRequirement.Require(flow.State.LastHitEvents.Count > 0 && flow.State.LastHitEvents.All(hit => hit.FormulaDamage == 0), "Blast fixture was not zero damage");
        BattleQueueStamp before = Prepare(host, flow);
        IBattleTickHost tick = host;
        for (int i = 0; i < 2500 && !flow.State.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Enemy); i++)
        {
            tick.TickActionSequence();
            host.PresentFinalForProof();
        }

        var target = flow.State.ActivePlayerFighter ?? throw new InvalidOperationException("final-player-unavailable");
        Godot.GD.Print($"NATIVE_FINAL_BLAST_OBSERVED hp={target.Hp} max={target.MaxHp} gauge={target.BlastGauge}");
        ProbeRequirement.Require(target.Hp > 0 && target.Hp < target.MaxHp && target.BlastGauge == 1000, "enemy did not trigger a nonlethal Blast");
        BattleQueueStamp after = flow.State.GetTechniqueScheduler().CaptureStamp();
        ProbeRequirement.Require(after.Count == 100 && after.Elapsed == before.Elapsed, "Blast slot missing");
        ProbeRequirement.Require(after.Events.Any(item => item?.Kind == BattleScheduledEventKind.BlastStart), "Blast event missing");
        for (int slot = 0; slot < before.Events.Length; slot++)
        {
            ProbeRequirement.Require(before.Events[slot] == after.Events[slot] && before.Generations[slot] == after.Generations[slot], "Blast changed a witness event");
        }

        Godot.GD.Print("NATIVE_FINAL_BLAST saturated=True cancel=synthetic resume=host witnesses=99");
    }

    /// <summary>Fills the queue with synthetic witnesses and cancels the real enemy script after it starts.</summary>
    /// <param name="host">Native production host.</param>
    /// <param name="flow">Final-phase battle flow.</param>
    /// <returns>Queue captured before the reaction starts.</returns>
    internal static BattleQueueStamp Prepare(GameHost host, BattleFlowController flow)
    {
        var queue = flow.State.GetTechniqueScheduler();
        for (int slot = 10; slot < 200 && queue.Count < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 500000000 + slot);
        }

        int hp = flow.State.ActivePlayerFighter?.Hp ?? 0;
        BattleQueueStamp before = queue.CaptureStamp();
        ProbeRequirement.Require(before.Count == 99, "could not fill queue with 99 witnesses");
        IBattleTickHost tick = host;
        for (int i = 0; i < 2500 && flow.PendingSequenceContext?.IsFinalRetaliation != true; i++)
        {
            tick.TickActionSequence();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(flow.PendingSequenceContext?.IsFinalRetaliation == true, "retaliation was not prepared");
        tick.TickActionSequence();
        host.CancelFinalActionForProof();
        ProbeRequirement.Require(flow.PendingSequenceContext?.IsFinalRetaliation == true, "cancel discarded prepared reaction");
        ProbeRequirement.Require(flow.State.ActivePlayerFighter?.Hp == hp && queue.MatchesStamp(before), "cancel mutated HP or existing events");
        return before;
    }

    /// <summary>Checks every retained slot after the source-priority KO insertion.</summary>
    /// <param name="queue">Actual scheduler.</param>
    /// <param name="before">Queue before the cancelled and retried reaction.</param>
    internal static void Verify(BattleTurnScheduler queue, BattleQueueStamp before)
    {
        BattleQueueStamp after = queue.CaptureStamp();
        ProbeRequirement.Require(after.Count == 100 && after.Elapsed == before.Elapsed, "reserved KO not present");
        for (int slot = 0; slot < before.Events.Length; slot++)
        {
            var original = before.Events[slot];
            ProbeRequirement.Require(before.Generations[slot] == after.Generations[slot], "witness generation changed");
            ProbeRequirement.Require(original is null || after.Events[slot] == original.Value with { Delay = original.Value.Delay + 2 }, "witness event changed");
        }
    }
}
