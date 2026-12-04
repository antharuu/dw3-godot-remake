using Dw3Production.Diagnostics.Field;
using Dw3Production.Simulation;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Checks copied status effects in native host playback with synthetic control inputs.</summary>
internal static class NativeFinalCopyStatusAssertions
{
    /// <summary>Drives one copied status through cancellation and successful playback.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Prepared final battle.</param>
    /// <param name="rng">Action's retained stream.</param>
    /// <param name="target">Artificially durable target.</param>
    /// <param name="effect">Selected decoded effect.</param>
    internal static void Run(GameHost host, BattleFlowController flow, BattleAttackProofRng rng, BattleFighter target, int effect)
    {
        var (flag, kind) = effect switch
        {
            BattleTechniqueEffect.Poison => (FighterFlags.Poisoned, BattleScheduledEventKind.PoisonDamage),
            BattleTechniqueEffect.Confusion => (FighterFlags.Confused, BattleScheduledEventKind.ConfusionEnd),
            BattleTechniqueEffect.Sleep => (FighterFlags.Asleep, BattleScheduledEventKind.SleepEnd),
            _ => throw new InvalidOperationException("unexpected probe effect"),
        };
        ProbeRequirement.Require((target.Flags & flag) == 0, "target already has selected status");
        flow.EnemyAct(rng);
        var context = flow.PendingSequenceContext ?? throw new InvalidOperationException($"copied action missing: {flow.FinalNaturalPreparationFailure}");
        var hit = context.HitEvents.Single();
        ProbeRequirement.Require(hit.Landed && !hit.TargetDefeated && hit.StatusStrength > 0, "status decision not successful");
        var queue = flow.State.GetTechniqueScheduler();
        var before = queue.CaptureStamp();
        int draws = rng.Count;
        ((IBattleTickHost)host).TickActionSequence();
        host.PresentFinalForProof();
        host.CancelFinalActionForProof();
        ProbeRequirement.Require(target.Hp == 1000000 && (target.Flags & flag) == 0 && queue.MatchesStamp(before) && rng.Count == draws, "cancellation mutated status action");
        if (effect != BattleTechniqueEffect.Poison)
        {
            rng.Enqueue(101);
        }

        for (int i = 0; i < 1600 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            ((IBattleTickHost)host).TickActionSequence();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(flow.Phase != BattleFlowPhase.ActionSequence && host.SequenceFailureForProof is null, "status playback failed");
        ProbeRequirement.Require((target.Flags & flag) != 0, "copied status missing after playback");
        ProbeRequirement.Require(queue.CaptureStamp().Events.Any(item => item?.Kind == kind && item?.Side == BattleSide.Player), "status event missing");
        int[] expected = effect == BattleTechniqueEffect.Poison ? [] : [101];
        ProbeRequirement.Require(rng.Draws.Skip(draws).SequenceEqual(expected), "unexpected duration RNG");
        GD.Print($"NATIVE_FINAL_COPY_STATUS effect={effect} PASS pack=25 target=synthetic cancel=synthetic ticks=manual");
    }
}
