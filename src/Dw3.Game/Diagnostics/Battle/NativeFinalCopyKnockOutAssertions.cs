using Dw3Production.Diagnostics.Field;
using Dw3Production.Simulation;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Checks an actual pack-backed copied knockout through native host playback.</summary>
internal static class NativeFinalCopyKnockOutAssertions
{
    /// <summary>Checks the deferred knockout decision and a synthetic playback cancellation.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Prepared final battle.</param>
    /// <param name="rng">Action's retained stream.</param>
    /// <param name="target">Artificially durable target.</param>
    internal static void Run(GameHost host, BattleFlowController flow, BattleAttackProofRng rng, BattleFighter target)
    {
        flow.EnemyAct(rng);
        var context = flow.PendingSequenceContext ?? throw new InvalidOperationException($"copied action missing: {flow.FinalNaturalPreparationFailure}");
        var hit = context.HitEvents.Single();
        ProbeRequirement.Require(hit.Landed && hit.KnockOutApplied && hit.TargetDefeated && hit.Damage == 0, "copied knockout marker missing");
        ProbeRequirement.Require(BattleActionResultPages.Build(context).Count == 0, "successful knockout showed a damage page");
        var queue = flow.State.GetTechniqueScheduler();
        var before = queue.CaptureStamp();
        int draws = rng.Count;
        ((IBattleTickHost)host).TickActionSequence();
        host.PresentFinalForProof();
        host.CancelFinalActionForProof();
        ProbeRequirement.Require(target.Hp == 1000000 && queue.MatchesStamp(before) && rng.Count == draws, "cancellation mutated knockout action");
        for (int i = 0; i < 1600 && target.Hp > 0 && host.SequenceFailureForProof is null; i++)
        {
            ((IBattleTickHost)host).TickActionSequence();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(host.SequenceFailureForProof is null && target.Hp == 0 && rng.Count == draws, "copied knockout did not commit once");
        ProbeRequirement.Require(flow.State.LastHitEvents.Any(item => item.KnockOutApplied && item.Damage == 0), "committed knockout marker missing");
        GD.Print("NATIVE_FINAL_COPY_KO PASS pack=25 target=synthetic cancel=synthetic ticks=manual");
    }
}
