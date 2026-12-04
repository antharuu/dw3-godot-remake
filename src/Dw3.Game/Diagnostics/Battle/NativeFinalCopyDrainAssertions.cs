using Dw3Production.Diagnostics.Field;
using Dw3Production.Simulation;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Exercises the copied HP drain using a pack-backed native battle.</summary>
internal static class NativeFinalCopyDrainAssertions
{
    /// <summary>Returns synthetic attacker stats for a visible drain amount.</summary>
    /// <param name="technique">Selected pack technique.</param>
    /// <returns>Fixture stats.</returns>
    internal static BattleStats FixtureStats(TechData technique)
    {
        var stats = new BattleStats();
        if (technique.Effect == BattleTechniqueEffect.Drain)
        {
            stats.Stats[BattleStat.Attack] = 1000;
            stats.Stats[BattleStat.Wisdom] = 1000;
        }

        return stats;
    }

    /// <summary>Runs the nonlethal drain and cancellation fixture.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Prepared final battle.</param>
    /// <param name="rng">Action stream.</param>
    /// <param name="target">Durable synthetic target.</param>
    internal static void Run(GameHost host, BattleFlowController flow, BattleAttackProofRng rng, BattleFighter target)
    {
        var attacker = flow.State.ActiveEnemyFighter ?? throw new InvalidOperationException("attacker missing");
        attacker.MaxHp = 1000000;
        attacker.Hp = 100;
        flow.EnemyAct(rng);
        var context = flow.PendingSequenceContext ?? throw new InvalidOperationException($"copied action missing: {flow.FinalNaturalPreparationFailure}");
        var hit = context.HitEvents.Single();
        ProbeRequirement.Require(hit.Landed && !hit.TargetDefeated && hit.Damage > 0, $"drain fixture needs nonzero nonlethal hit: landed={hit.Landed} defeated={hit.TargetDefeated} damage={hit.Damage} formula={hit.FormulaDamage}");
        int draws = rng.Count;
        ((IBattleTickHost)host).TickActionSequence();
        host.PresentFinalForProof();
        host.CancelFinalActionForProof();
        ProbeRequirement.Require(target.Hp == 1000000 && attacker.Hp == 100 && rng.Count == draws, "cancel mutated drain");
        for (int i = 0; i < 1600 && flow.ActionResult?.Page.Key != "drainHp" && host.SequenceFailureForProof is null; i++)
        {
            ((IBattleTickHost)host).TickActionSequence();
            host.PresentFinalForProof();
        }

        var technique = flow.FinalCopiedTechnique ?? throw new InvalidOperationException("copied technique missing");
        int power = technique.EffectPower * (attacker.Special ? 2 : 1);
        int expected = Math.Min(1000000, 100 + (hit.FormulaDamage * power / 128));
        ProbeRequirement.Require(flow.ActionResult?.Page.Key == "drainHp" && host.SequenceFailureForProof is null && target.Hp < 1000000 && attacker.Hp == expected && rng.Count == draws, "drain commit differed");
        host.CancelFinalActionForProof();
        for (int i = 0; i < 1600 && flow.Phase == BattleFlowPhase.ActionSequence && host.SequenceFailureForProof is null; i++)
        {
            ((IBattleTickHost)host).TickActionSequence();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(flow.Phase != BattleFlowPhase.ActionSequence && host.SequenceFailureForProof is null && attacker.Hp == expected && rng.Count == draws, "drain tail did not finish exactly once");
        GD.Print("NATIVE_FINAL_COPY_DRAIN PASS pack=25 target=synthetic cancel=synthetic ticks=manual tail=finished");
    }
}
