using Dw3.Data;
using Dw3Production.Conversion;
using Dw3Production.Diagnostics.Field;
using Dw3Production.Presentation;
using Dw3Production.Simulation;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Drives a final reaction through the native host with pack-backed scripts.</summary>
public partial class NativeFinalRetaliationProof : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            Run(this);
            GD.Print("NATIVE_FINAL_RETALIATION PASS input=direct-flow synthetic-confirm manual-ticks headless");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_RETALIATION FAIL {error}");
            GetTree().Quit(1);
        }
    }

    /// <summary>Builds a prepared final-phase fixture from the supplied data pack.</summary>
    /// <param name="parent">Native scene parent for the renderer.</param>
    private static void Run(Node parent)
    {
        string root = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_DATA") ?? throw new InvalidOperationException("pack root missing");
        using var loader = new BattleDataPackLoader(new DataPackReader(root));
        var techs = loader.LoadTechs().Techs.ToDictionary(pair => pair.Key, pair => BattleSetupFactory.ToTech(pair.Value));
        var fighters = loader.LoadFighters();
        var enemies = BattleSetupFactory.BuildEnemies(loader.LoadEncounters(), 0x144, fighters);
        var final = enemies[2] ?? throw new InvalidOperationException("final fighter absent");
        int playerId = fighters.DigimonOrdered[0].Id;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = playerId, Hp = 10000, MaxHp = 10000 };
        setup.Enemies[0] = final;
        var rng = new BattleAttackProofRng(127);
        var state = BattleState.InitFighters(setup, playerId, rng);
        state.Kind = 6;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var text = loader.LoadBattleText();
        var flow = new BattleFlowController { Techs = techs, PlayerBasicTech = techs[1], Text = new BattleTextCatalog(text) };
        flow.Start(state);
        using var renderer = new BattleRenderer(parent, root);
        renderer.BuildModels(loader.ModelPath(playerId), loader.ModelPath(final.Fighter), "player", "enemy", final.Fighter);
        renderer.SetOpeningCamera();
        var host = new GameHost(flow, text, new BattleItemsData([]), rng);
        host.ConfigureFinalEntranceProof(root, loader, renderer);
        try
        {
            Drive(host, flow, rng);
        }
        finally
        {
            host.Free();
        }
    }

    /// <summary>Checks the player-result boundary and subsequent actual enemy playback.</summary>
    /// <param name="host">Native production host.</param>
    /// <param name="flow">Prepared battle.</param>
    /// <param name="rng">Deterministic action stream.</param>
    private static void Drive(GameHost host, BattleFlowController flow, BattleAttackProofRng rng)
    {
        bool confirm = false;
        host.SetFinalConfirmForProof(() => confirm);
        ProbeRequirement.Require(flow.Choose(BattleCommand.Attack, 0, rng), "player attack refused");
        ProbeRequirement.Require(flow.State.LastHitEvents.Count > 0 && flow.State.LastHitEvents.All(hit => hit.FormulaDamage == 0), "fixture attack was not zero damage");
        var scheduler = flow.State.GetTechniqueScheduler();
        var stamp = scheduler.CaptureStamp();
        int draws = rng.Count;
        int hp = (flow.State.ActivePlayerFighter ?? throw new InvalidOperationException("final-player-unavailable")).Hp;
        int mp = (flow.State.ActiveEnemyFighter ?? throw new InvalidOperationException("final-enemy-unavailable")).Mp;
        IBattleTickHost tick = host;
        for (int i = 0; i < 1600 && flow.ActionResult is null; i++)
        {
            tick.TickActionSequence();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(flow.ActionResult is not null, "player result did not appear");
        ProbeRequirement.Require(rng.Count == draws && scheduler.MatchesStamp(stamp) && flow.State.ActiveEnemyFighter.Mp == mp, "state changed before player result confirmation");
        confirm = true;
        for (int i = 0; i < 2400 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            tick.TickActionSequence();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(flow.Phase != BattleFlowPhase.ActionSequence, "enemy retaliation did not finish");
        ProbeRequirement.Require(flow.State.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Enemy), "enemy action did not resolve");
        ProbeRequirement.Require(flow.State.ActivePlayerFighter.Hp < hp && flow.State.ActiveEnemyFighter.Mp == mp, "retaliation damage or MP incorrect");
    }
}
