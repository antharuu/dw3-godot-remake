using Dw3Production.Diagnostics.Field;
using Dw3Production.Simulation;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Exercises a copied attack reduction through the native host.</summary>
internal static class NativeFinalCopyLoweringAssertions
{
    /// <summary>Checks preparation, cancellation and completed playback.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Final battle flow.</param>
    /// <param name="rng">Action random source.</param>
    /// <param name="target">Artificially durable target.</param>
    internal static void Run(GameHost host, BattleFlowController flow, BattleAttackProofRng rng, BattleFighter target)
    {
        int before = target.Boosts[0];
        flow.EnemyAct(rng);
        var context = flow.PendingSequenceContext ?? throw new InvalidOperationException($"lowering missing: phase={flow.Phase} final={flow.FinalPresentation} natural={flow.FinalNaturalPreparationFailure} action={flow.FinalActionFailure} queue={flow.State.GetTechniqueScheduler().NextKind}");
        var hit = context.HitEvents.Single();
        ProbeRequirement.Require(hit.Landed && !hit.TargetDefeated, "lowering needs a nonlethal hit");
        int lowered = target.Boosts[0];
        var queue = flow.State.GetTechniqueScheduler();
        ProbeRequirement.Require(lowered < before && queue.CaptureStamp().Events.Any(item => item is { Kind: BattleScheduledEventKind.AttackBoostEnd, Side: BattleSide.Player }), "lowering or expiry missing");
        int draws = rng.Count;
        ((IBattleTickHost)host).TickActionSequence();
        host.PresentFinalForProof();
        host.CancelFinalActionForProof();
        ProbeRequirement.Require(target.Boosts[0] == lowered && rng.Count == draws, "cancellation repeated lowering");
        bool observedMessage = false;
        for (int i = 0; i < 1600 && flow.Phase == BattleFlowPhase.ActionSequence && host.SequenceFailureForProof is null; i++)
        {
            ((IBattleTickHost)host).TickActionSequence();
            host.PresentFinalForProof();
            observedMessage |= flow.ActionResult?.Page.Key == "lowerAttack";
        }

        ProbeRequirement.Require(observedMessage, "lowering event page missing");
        ProbeRequirement.Require(flow.Phase != BattleFlowPhase.ActionSequence && host.SequenceFailureForProof is null && target.Boosts[0] == lowered, "lowering playback incomplete");
        GD.Print("NATIVE_FINAL_COPY_LOWERING PASS pack=25 target=synthetic cancel=synthetic ticks=manual");
    }
}
