using Dw3.Data;
using Dw3Production.Conversion;
using Dw3Production.Diagnostics.Field;
using Dw3Production.Presentation;
using Dw3Production.Session;
using Dw3Production.Simulation;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Attempts the complete pack-backed final encounter without forcing any knockout or outcome.</summary>
public partial class NativeFinalEncounterRun : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            Run(this);
            GD.Print("NATIVE_FINAL_ENCOUNTER PASS input=direct-flow confirm=synthetic ticks=manual rng=seeded-lcg");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_ENCOUNTER FAIL {error}");
            GetTree().Quit(1);
        }
    }

    /// <summary>Loads encounter, combatants, techniques, models and scripts from the selected local pack.</summary>
    /// <param name="parent">Native renderer parent.</param>
    private static void Run(Node parent)
    {
        string root = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_DATA") ?? throw new InvalidOperationException("pack root missing");
        using var loader = new BattleDataPackLoader(new DataPackReader(root));
        var fighters = loader.LoadFighters();
        var enemies = BattleSetupFactory.BuildEnemies(loader.LoadEncounters(), 0x144, fighters);
        var first = enemies[0] ?? throw new InvalidOperationException("first enemy missing");
        var items = loader.LoadBattleItems();
        var session = PlayerSession.CreateDebug(fighters, items);
        var seed = session.Partners[0]?.BattleSeed ?? throw new InvalidOperationException("debug partner missing");
        int playerId = seed.Id;
        int initialExp = session.Partners[0]?.Growth?.Exp ?? throw new InvalidOperationException("growth missing");
        var stats = new BattleStats { Level = 99 };
        stats.Stats[BattleStat.Attack] = 100000;
        stats.Stats[BattleStat.Defense] = 999;
        stats.Stats[BattleStat.Speed] = 999;
        stats.Stats[BattleStat.Spirit] = 999;
        seed.Hp = seed.MaxHp = 9999;
        seed.Mp = seed.MaxMp = 9999;
        seed.Stats = stats;
        seed.FormStats = new Dictionary<int, BattleStats>();
        var setup = new BattleSetup { Battle = 0x144, Enemies = enemies, Partners = session.BuildParty() };
        var rng = new LinearCongruentialRng(12345);
        var state = BattleState.InitFighters(setup, playerId, rng);
        var text = loader.LoadBattleText();
        var techs = loader.LoadTechs().Techs.ToDictionary(pair => pair.Key, pair => BattleSetupFactory.ToTech(pair.Value));
        var flow = new BattleFlowController { Techs = techs, PlayerBasicTech = techs[1], Text = new BattleTextCatalog(text) };
        flow.Start(state);
        using var renderer = new BattleRenderer(parent, root);
        renderer.BuildModels(loader.ModelPath(playerId), loader.ModelPath(first.Fighter), "player", "enemy", first.Fighter);
        renderer.SetOpeningCamera();
        var host = new GameHost(flow, text, items, rng);
        host.ConfigureFinalEntranceProof(root, loader, renderer);
        host.ConfigureFinalReportProof(session, loader, 0x144);
        try
        {
            Drive(host, flow, rng);
            host.ResolveVictoryForProof(loader, flow);
            ProbeRequirement.Require(renderer.VictoryAudioStarts == 0, "final victory started a jingle");
            ProbeRequirement.Require(host.FinalViewForProof() is not null, "final battle view missing");
            NativeFinalReportAssertions.Complete(host, session, initialExp);
        }
        finally
        {
            host.Free();
        }
    }

    /// <summary>Drives genuine rules and Host playback through synthetic direct commands and manual ticks.</summary>
    /// <param name="host">Native production host.</param>
    /// <param name="flow">Loaded final encounter.</param>
    /// <param name="rng">Seeded production stream.</param>
    private static void Drive(GameHost host, BattleFlowController flow, IBattleRng rng)
    {
        host.SetFinalConfirmForProof(() => true);
        IBattleTickHost tick = host;
        string previous = string.Empty;
        bool finalResultVisible = false;
        for (int frame = 0; frame < 20000 && flow.Phase != BattleFlowPhase.Ended; frame++)
        {
            string current = $"kind={flow.State.Kind} phase={flow.Phase} final={flow.FinalPresentation} playerHp={flow.State.ActivePlayerFighter?.Hp} enemyHp={flow.State.ActiveEnemyFighter?.Hp}";
            if (current != previous)
            {
                GD.Print($"NATIVE_FINAL_STEP frame={frame} {current}");
                previous = current;
            }

            if (!tick.TickActorTransition())
            {
                Step(flow, rng, tick);
            }

            finalResultVisible |= flow.State.Kind == 6 && flow.ActionResult is not null && host.FinalViewForProof()?.MessageVisible == true;
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(finalResultVisible, "final action result was not exposed in the host view");
        ProbeRequirement.Require(flow.Outcome == BattleOutcome.Won, $"encounter did not reach actual victory: outcome={flow.Outcome} phase={flow.Phase} final={flow.FinalPresentation}");
    }

    /// <summary>Delivers one synthetic command or advances the actual host action runner.</summary>
    /// <param name="flow">Current battle flow.</param>
    /// <param name="rng">Shared real RNG.</param>
    /// <param name="tick">Production host tick interface.</param>
    private static void Step(BattleFlowController flow, IBattleRng rng, IBattleTickHost tick)
    {
        if (flow.Phase == BattleFlowPhase.PlayerCommand)
        {
            ProbeRequirement.Require(flow.Choose(BattleCommand.Attack, 0, rng), "synthetic player attack refused");
        }
        else if (flow.Phase == BattleFlowPhase.EnemyTurn)
        {
            tick.EnemyAct();
        }
        else if (flow.Phase == BattleFlowPhase.ActionSequence)
        {
            tick.TickActionSequence();
        }
    }
}
