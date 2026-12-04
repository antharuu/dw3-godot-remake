using Dw3.Data;
using Dw3Production.Conversion;
using Dw3Production.Diagnostics.Field;
using Dw3Production.Presentation;
using Dw3Production.Simulation;
using Godot;
using TechData = Dw3Production.Simulation.TechData;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Observes the final reaction's script-qualified knockout through the native host.</summary>
public partial class NativeFinalKnockoutProof : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            Run(this, 12, false, false);
            Run(this, 6, false, false);
            Run(this, 6, true, false);
            Run(this, 6, true, true);
            GD.Print("NATIVE_FINAL_KNOCKOUT PASS player_action=synthetic player_script=synthetic enemy_script=pack rng=lcg-seeded input=direct-flow confirm=synthetic ticks=manual");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_KNOCKOUT FAIL {error}");
            GetTree().Quit(1);
        }
    }

    /// <summary>Creates a pack-backed action and final enemy.</summary>
    /// <param name="parent">Native renderer parent.</param>
    /// <param name="selector">Player technique script to compare.</param>
    /// <param name="saturated">Whether to exercise a full queue with cancellation and retry.</param>
    /// <param name="blast">Whether to exercise a nonlethal Blast threshold instead of KO.</param>
    private static void Run(Node parent, int selector, bool saturated, bool blast)
    {
        string root = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_DATA") ?? throw new InvalidOperationException("pack root missing");
        using var loader = new BattleDataPackLoader(new DataPackReader(root));
        var techs = loader.LoadTechs().Techs.ToDictionary(pair => pair.Key, pair => BattleSetupFactory.ToTech(pair.Value));
        var fighters = loader.LoadFighters();
        var final = BattleSetupFactory.BuildEnemies(loader.LoadEncounters(), 0x144, fighters)[2] ?? throw new InvalidOperationException("final fighter absent");
        int playerId = fighters.DigimonOrdered[0].Id;
        var action = new TechData { Id = 900001, Script = selector, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40 };
        var scripts = new NativeFinalSyntheticTriggerProvider(new PackActionScriptProvider(loader), playerId, selector);
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = playerId, Hp = blast ? 10000 : 1, MaxHp = blast ? 10000 : 1000, Mp = 9999, MaxMp = 9999, Blast = blast ? new BattleBlastConfiguration(99, 0, []) : null };
        setup.Enemies[0] = final;
        var rng = new LinearCongruentialRng(12345);
        var state = BattleState.InitFighters(setup, playerId, rng);
        state.Kind = 6;
        if (blast)
        {
            (state.ActivePlayerFighter ?? throw new InvalidOperationException("final-player-unavailable")).BlastGauge = 999;
        }

        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var text = loader.LoadBattleText();
        var flow = new BattleFlowController { Techs = techs, PlayerTechniques = [new BattleTechnique(action.Id, "fixture", action)], Text = new BattleTextCatalog(text) };
        flow.Start(state);
        using var renderer = new BattleRenderer(parent, root);
        renderer.BuildModels(loader.ModelPath(playerId), loader.ModelPath(final.Fighter), "player", "enemy", final.Fighter);
        renderer.SetOpeningCamera();
        var host = new GameHost(flow, text, new BattleItemsData([]), rng);
        host.ConfigureFinalEntranceProof(root, loader, renderer, scripts);
        try
        {
            if (blast)
            {
                NativeFinalCapacityHostProof.DriveBlast(host, flow, rng, action);
            }
            else
            {
                Drive(host, flow, rng, action, selector, saturated);
            }
        }
        finally
        {
            host.Free();
        }
    }

    /// <summary>Runs a real technique and inspects the knockout while the result page is open.</summary>
    /// <param name="host">Native production host.</param>
    /// <param name="flow">Prepared final battle.</param>
    /// <param name="rng">Seeded production stream.</param>
    /// <param name="action">Pack-backed technique.</param>
    /// <param name="selector">Triggering player script.</param>
    /// <param name="saturated">Whether to exercise a full queue with cancellation and retry.</param>
    private static void Drive(GameHost host, BattleFlowController flow, IBattleRng rng, TechData action, int selector, bool saturated)
    {
        host.SetFinalConfirmForProof(() => true);
        ProbeRequirement.Require(flow.Choose(BattleCommand.Technique, action.Id, rng), "technique refused");
        ProbeRequirement.Require(flow.State.LastHitEvents.Count > 0 && flow.State.LastHitEvents.All(hit => hit.FormulaDamage == 0), "fixture technique was not zero damage");
        BattleQueueStamp? saturation = saturated ? NativeFinalCapacityHostProof.Prepare(host, flow) : null;
        IBattleTickHost tick = host;
        for (int i = 0; i < 2500 && !flow.State.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Enemy); i++)
        {
            tick.TickActionSequence();
            host.PresentFinalForProof();
        }

        var state = flow.State;
        ProbeRequirement.Require(state.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Enemy && hit.TargetDefeated), "reaction did not defeat player");
        ProbeRequirement.Require(flow.ActionResult is not null && state.ActivePlayerFighter?.Hp == 0, "knockout result not open");
        bool queued = state.GetTechniqueScheduler().HasPendingKnockout;
        ProbeRequirement.Require(queued == (selector != 12), "incorrect knockout queue state");
        ProbeRequirement.Require(state.Outcome == (queued ? BattleOutcome.None : BattleOutcome.Lost), "unexpected knockout outcome");
        if (saturation is not null)
        {
            NativeFinalCapacityHostProof.Verify(state.GetTechniqueScheduler(), saturation);
        }

        GD.Print($"NATIVE_FINAL_KNOCKOUT case={selector} saturated={saturated} hp=0 queue={queued} outcome={state.Outcome} phase={flow.Phase}");
    }
}
