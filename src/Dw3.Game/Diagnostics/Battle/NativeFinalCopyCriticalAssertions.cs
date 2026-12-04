using Dw3Production.Diagnostics.Field;
using Dw3Production.Simulation;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Exercises a pack-derived critical copied technique through the host.</summary>
internal static class NativeFinalCopyCriticalAssertions
{
    /// <summary>Runs a copied action and synthetic cancellation without replaying RNG.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Prepared final battle.</param>
    /// <param name="rng">Action stream.</param>
    /// <param name="target">Durable synthetic target.</param>
    internal static void Run(GameHost host, BattleFlowController flow, BattleAttackProofRng rng, BattleFighter target)
    {
        flow.EnemyAct(rng);
        var context = flow.PendingSequenceContext ?? throw new InvalidOperationException($"copied critical missing: {flow.FinalNaturalPreparationFailure}");
        var hit = context.HitEvents.Single();
        ProbeRequirement.Require(hit.Landed && !hit.TargetDefeated, "critical fixture needs a nonlethal hit");
        int draws = rng.Count;
        ((IBattleTickHost)host).TickActionSequence();
        host.PresentFinalForProof();
        host.CancelFinalActionForProof();
        ProbeRequirement.Require(target.Hp == 1000000 && rng.Count == draws, "critical cancellation mutated state");
        for (int i = 0; i < 1600 && flow.Phase == BattleFlowPhase.ActionSequence && host.SequenceFailureForProof is null; i++)
        {
            ((IBattleTickHost)host).TickActionSequence();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(flow.Phase != BattleFlowPhase.ActionSequence && host.SequenceFailureForProof is null && target.Hp == 1000000 - hit.Damage && rng.Count == draws, "critical action did not finish once");
        GD.Print("NATIVE_FINAL_COPY_CRITICAL PASS pack=25 target=synthetic cancel=synthetic ticks=manual");
    }
}
