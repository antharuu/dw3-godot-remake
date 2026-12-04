using Dw3.Data;
using Dw3Production.Conversion;
using Dw3Production.Diagnostics.Field;
using Dw3Production.Presentation;
using Dw3Production.Simulation;
using Godot;
using TechData = Dw3Production.Simulation.TechData;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Exercises the pack-backed final restoration against a saturated scheduler.</summary>
public partial class NativeFinalRestorationSaturationProof : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            if (System.Environment.GetEnvironmentVariable("DW3_FINAL_RESTORATION_MISS") != "1")
            {
                Run(this, false);
            }

            Run(this, true);
            GD.Print("NATIVE_FINAL_RESTORATION_SATURATION PASS pack=25 player_action=synthetic input=direct-flow confirm=synthetic ticks=manual cancel=synthetic");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_RESTORATION_SATURATION FAIL {error}");
            GetTree().Quit(1);
        }
    }

    /// <summary>Builds a host with a final enemy and a synthetic player fixture.</summary>
    /// <param name="parent">Native renderer parent.</param>
    /// <param name="blast">Whether the target starts near Blast.</param>
    private static void Run(Node parent, bool blast)
    {
        string root = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_DATA") ?? throw new InvalidOperationException("pack root missing");
        using var loader = new BattleDataPackLoader(new DataPackReader(root));
        var techs = loader.LoadTechs().Techs.ToDictionary(pair => pair.Key, pair => BattleSetupFactory.ToTech(pair.Value));
        var fighters = loader.LoadFighters();
        var enemy = BattleSetupFactory.BuildEnemies(loader.LoadEncounters(), 0x144, fighters)[2] ?? throw new InvalidOperationException("final fighter absent");
        int playerId = fighters.DigimonOrdered[0].Id;
        var stats = new BattleStats { Level = 10 };
        stats.Stats[BattleStat.Attack] = 1000;
        stats.Stats[BattleStat.Speed] = 100;
        stats.Stats[BattleStat.Wisdom] = System.Environment.GetEnvironmentVariable("DW3_FINAL_RESTORATION_MISS") == "1" ? 10000 : 0;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = playerId, Hp = 10000, MaxHp = 10000, Stats = stats, Blast = blast ? new BattleBlastConfiguration(99, 0, []) : null };
        setup.Enemies[0] = enemy;
        var rng = new BattleAttackProofRng(0);
        var state = BattleState.InitFighters(setup, playerId, rng);
        state.Kind = 6;
        state.Enemies[2] = BattleFighter.FromEnemy(enemy);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 1000000000);
        var text = loader.LoadBattleText();
        var playerAction = new TechData { Id = 900001, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 };
        var scripts = new NativeFinalSyntheticTriggerProvider(new PackActionScriptProvider(loader), playerId, 6);
        var flow = new BattleFlowController { Techs = techs, PlayerBasicTech = playerAction, Text = new BattleTextCatalog(text) };
        flow.Start(state);
        using var renderer = new BattleRenderer(parent, root);
        renderer.BuildModels(loader.ModelPath(playerId), loader.ModelPath(enemy.Fighter), "player", "enemy", enemy.Fighter);
        ProbeRequirement.Require(renderer.BuildStage(loader.StagePath(18), 18), "fixture arena unavailable");
        var host = new GameHost(flow, text, new BattleItemsData([]), rng);
        host.ConfigureFinalEntranceProof(root, loader, renderer, scripts);
        try
        {
            Drive(host, flow, rng, blast);
        }
        finally
        {
            host.Free();
        }
    }

    /// <summary>Causes the source weakness, then drives restoration with synthetic confirmations.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Final-phase battle.</param>
    /// <param name="rng">Deterministic counting RNG.</param>
    /// <param name="blast">Expected capacity event.</param>
    private static void Drive(GameHost host, BattleFlowController flow, BattleAttackProofRng rng, bool blast)
    {
        host.SetFinalConfirmForProof(() => true);
        IBattleTickHost tick = host;
        for (int action = 0; action < 3; action++)
        {
            flow.State.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
            ProbeRequirement.Require(flow.Choose(BattleCommand.Attack, 0, rng), "weakness attack refused");
            ProbeRequirement.Require(flow.State.LastHitEvents.Any(hit => hit.FormulaDamage > 0), "weakness attack did not damage");
            for (int frame = 0; frame < 2500 && flow.Phase == BattleFlowPhase.ActionSequence; frame++)
            {
                tick.TickActionSequence();
                host.PresentFinalForProof();
            }
        }

        ProbeRequirement.Require(flow.FinalEnemyWeakened, "weakness not applied");
        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        _ = flow.Choose(BattleCommand.Attack, 0, rng);
        ProbeRequirement.Require(flow.Phase == BattleFlowPhase.EnemyTurn, "restoration turn not selected");
        tick.EnemyAct();
        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.RestorationAnnouncement, "restoration announcement missing");
        var target = flow.State.ActivePlayerFighter ?? throw new InvalidOperationException("final-player-unavailable");
        target.Hp = blast ? 10000 : 1;
        target.BlastGauge = blast ? 999 : 0;
        Fill(flow.State.GetTechniqueScheduler());
        if (System.Environment.GetEnvironmentVariable("DW3_FINAL_RESTORATION_MISS") == "1")
        {
            rng.Enqueue(127, 63, 23);
        }

        StartAndVerify(host, flow, rng, blast);
    }

    /// <summary>Fills all source slots with stable synthetic witnesses.</summary>
    /// <param name="queue">Battle queue.</param>
    private static void Fill(BattleTurnScheduler queue)
    {
        for (int slot = 10; slot < 200 && queue.Count < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 1500000000 + slot);
        }

        ProbeRequirement.Require(queue.Count == 99, "restoration witnesses not full");
    }

    /// <summary>Verifies preserved witnesses after cancellation and restoration hit.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Battle flow.</param>
    /// <param name="rng">Counting RNG.</param>
    /// <param name="blast">Expected event kind.</param>
    private static void StartAndVerify(GameHost host, BattleFlowController flow, BattleAttackProofRng rng, bool blast)
    {
        IBattleTickHost tick = host;
        for (int frame = 0; frame < 2500 && flow.Phase == BattleFlowPhase.FinalTransition; frame++)
        {
            tick.TickActorTransition();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(flow.Phase == BattleFlowPhase.ActionSequence, "restoration action not prepared");
        bool miss = System.Environment.GetEnvironmentVariable("DW3_FINAL_RESTORATION_MISS") == "1";
        var hit = flow.PendingSequenceContext?.HitEvents.Single() ?? throw new InvalidOperationException("restoration hit missing");
        var sourceEnemy = flow.State.ActiveEnemyFighter ?? throw new InvalidOperationException("enemy unavailable");
        var sourcePlayer = flow.State.ActivePlayerFighter ?? throw new InvalidOperationException("player unavailable");
        var sourceTech = flow.State.Techs[sourceEnemy.Techs[2]];
        ProbeRequirement.Require(hit.Landed != miss, $"unexpected restoration landing landed={hit.Landed} icon={sourceTech.Icon} accuracy={sourceTech.Accuracy} playerSpeed={sourcePlayer.Stats.Stats[BattleStat.Speed]} playerWisdom={sourcePlayer.Stats.Stats[BattleStat.Wisdom]} draws={rng.DrawsSince(0)}");
        var queue = flow.State.GetTechniqueScheduler();
        var before = queue.CaptureStamp();
        int hp = (flow.State.ActivePlayerFighter ?? throw new InvalidOperationException("final-player-unavailable")).Hp;
        int draws = rng.Count;
        host.CancelFinalActionForProof();
        ProbeRequirement.Require(queue.MatchesStamp(before) && rng.Count == draws && flow.State.ActivePlayerFighter.Hp == hp, "restoration cancellation changed state");
        BattleScheduledEventKind expected = blast ? BattleScheduledEventKind.BlastStart : BattleScheduledEventKind.KnockOut;
        for (int frame = 0; frame < 2500 && queue.CaptureStamp().Events[99]?.Kind != expected; frame++)
        {
            tick.TickActionSequence();
            host.PresentFinalForProof();
        }

        var after = queue.CaptureStamp();
        ProbeRequirement.Require(!miss || flow.State.ActivePlayerFighter.Hp == hp, "miss changed player hp");
        ProbeRequirement.Require(after.Count == 100 && after.Events[99]?.Kind == expected, $"restoration reserved event missing count={after.Count} slot99={after.Events[99]?.Kind} hp={flow.State.ActivePlayerFighter.Hp} gauge={flow.State.ActivePlayerFighter.BlastGauge} hitcount={flow.State.LastHitEvents.Count} phase={flow.Phase} failure={host.SequenceFailureForProof}");
        for (int slot = 0; slot < 99; slot++)
        {
            var original = before.Events[slot] ?? throw new InvalidOperationException("empty witness");
            var desired = original with { Delay = original.Delay + (blast ? 0 : 2) };
            ProbeRequirement.Require(after.Events[slot] == desired && after.Generations[slot] == before.Generations[slot], "restoration witness changed");
        }

        ProbeRequirement.Require(rng.Count == draws, "restoration action redrew RNG after cancellation");
        GD.Print($"NATIVE_FINAL_RESTORATION case={(blast ? "blast" : "ko")} witnesses=99 cancel=synthetic");
    }
}
