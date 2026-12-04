using Dw3.Data;
using Dw3Production.Conversion;
using Dw3Production.Diagnostics.Field;
using Dw3Production.Presentation;
using Dw3Production.Simulation;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Exercises the pack-backed final natural action with a saturated scheduler.</summary>
public partial class NativeFinalNaturalSaturationProof : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            Run(this, false);
            Run(this, true);
            GD.Print("NATIVE_FINAL_NATURAL_SATURATION PASS pack=25 input=direct-flow confirm=synthetic ticks=manual cancel=synthetic");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_NATURAL_SATURATION FAIL {error}");
            GetTree().Quit(1);
        }
    }

    /// <summary>Builds and drives a pack-backed final enemy in one synthetic capacity case.</summary>
    /// <param name="parent">Renderer parent.</param>
    /// <param name="blast">Whether the target starts near the Blast threshold.</param>
    private static void Run(Node parent, bool blast)
    {
        string root = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_DATA") ?? throw new InvalidOperationException("pack root missing");
        using var loader = new BattleDataPackLoader(new DataPackReader(root));
        var techs = loader.LoadTechs().Techs.ToDictionary(pair => pair.Key, pair => BattleSetupFactory.ToTech(pair.Value));
        var fighters = loader.LoadFighters();
        var enemy = BattleSetupFactory.BuildEnemies(loader.LoadEncounters(), 0x144, fighters)[2] ?? throw new InvalidOperationException("final fighter absent");
        int playerId = fighters.DigimonOrdered[0].Id;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = playerId, Hp = blast ? 10000 : 1, MaxHp = 10000, Blast = blast ? new BattleBlastConfiguration(99, 0, []) : null };
        setup.Enemies[0] = enemy;
        var rng = new BattleAttackProofRng(0, Enumerable.Range(0, 64));
        var state = BattleState.InitFighters(setup, playerId, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = techs[443].Copy();
        if (blast)
        {
            (state.ActivePlayerFighter ?? throw new InvalidOperationException("final-player-unavailable")).BlastGauge = 999;
        }

        Fill(state);
        var text = loader.LoadBattleText();
        var flow = new BattleFlowController { Techs = techs, Text = new BattleTextCatalog(text) };
        flow.Start(state);
        using var renderer = new BattleRenderer(parent, root);
        renderer.BuildModels(loader.ModelPath(playerId), loader.ModelPath(enemy.Fighter), "player", "enemy", enemy.Fighter);
        var host = new GameHost(flow, text, new BattleItemsData([]), rng);
        host.ConfigureFinalEntranceProof(root, loader, renderer);
        try
        {
            Drive(host, flow, rng, blast);
        }
        finally
        {
            host.Free();
        }
    }

    /// <summary>Fills source capacity with stable synthetic event witnesses.</summary>
    /// <param name="state">Final battle state.</param>
    private static void Fill(BattleState state)
    {
        var queue = state.GetTechniqueScheduler();
        queue.EnqueueTurn(BattleSide.Player, 1000000000);
        queue.EnqueueTurn(BattleSide.Enemy, 0);
        for (int slot = 0; slot < 97; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 1500000000 + slot);
        }
    }

    /// <summary>Checks cancellation and committed event against all retained source slots.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Final battle flow.</param>
    /// <param name="rng">Deterministic counting RNG.</param>
    /// <param name="blast">Expected event family.</param>
    private static void Drive(GameHost host, BattleFlowController flow, BattleAttackProofRng rng, bool blast)
    {
        host.SetFinalConfirmForProof(() => true);
        IBattleTickHost tick = host;
        int actionDrawStart = rng.Count;
        tick.EnemyAct();
        ProbeRequirement.Require(rng.Draws.Skip(actionDrawStart).Distinct().Count() >= 2, $"natural action must consume distinct RNG values draws={rng.DrawsSince(actionDrawStart)}");
        ProbeRequirement.Require(flow.Phase == BattleFlowPhase.ActionSequence, $"natural action refused failure={flow.FinalActionFailure} exception={flow.FinalNaturalPreparationFailure}");
        var queue = flow.State.GetTechniqueScheduler();
        var before = queue.CaptureStamp();
        ProbeRequirement.Require(before.Count == 99, "natural witnesses not full");
        int hp = (flow.State.ActivePlayerFighter ?? throw new InvalidOperationException("final-player-unavailable")).Hp;
        int draws = rng.Count;
        host.CancelFinalActionForProof();
        ProbeRequirement.Require(queue.MatchesStamp(before) && rng.Count == draws && flow.State.ActivePlayerFighter.Hp == hp, "natural cancel changed state");
        for (int frame = 0; frame < 2500 && flow.State.LastHitEvents.Count == 0; frame++)
        {
            tick.TickActionSequence();
            host.PresentFinalForProof();
        }

        var after = queue.CaptureStamp();
        BattleScheduledEventKind expected = blast ? BattleScheduledEventKind.BlastStart : BattleScheduledEventKind.KnockOut;
        ProbeRequirement.Require(after.Count == 100 && after.Events[99]?.Kind == expected, "natural reserved event missing");
        for (int slot = 0; slot < 99; slot++)
        {
            var original = before.Events[slot] ?? throw new InvalidOperationException("empty witness");
            var desired = original with { Delay = original.Delay + (blast ? 0 : 2) };
            ProbeRequirement.Require(after.Events[slot] == desired && after.Generations[slot] == before.Generations[slot], "natural witness changed");
        }

        ProbeRequirement.Require(rng.Count == draws, "natural action redrew RNG after cancellation");
        GD.Print($"NATIVE_FINAL_NATURAL case={(blast ? "blast" : "ko")} witnesses=99 cancel=synthetic");
    }
}
