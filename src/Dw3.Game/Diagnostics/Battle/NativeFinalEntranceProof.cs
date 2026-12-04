using Dw3.Data;
using Dw3Production.Conversion;
using Dw3Production.Diagnostics.Field;
using Dw3Production.Presentation;
using Dw3Production.Simulation;
using Godot;
using BattleEnemy = Dw3Production.Simulation.BattleEnemy;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Exercises the actual GameHost entrance callback in a headless native process.</summary>
public partial class NativeFinalEntranceProof : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            CheckHostCompletion(false, false);
            CheckHostCompletion(false, true);
            CheckHostCompletion(true, false);
            GD.Print("NATIVE_FINAL_ENTRANCE PASS host=production");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_ENTRANCE FAIL {error}");
            GetTree().Quit(1);
        }
    }

    /// <summary>Prepares the third enemy and drives its physical host entrance.</summary>
    /// <param name="host">Native production host.</param>
    /// <param name="flow">Active final encounter.</param>
    /// <param name="rng">Shared random stream.</param>
    private static void CheckLastEntrance(GameHost host, BattleFlowController flow, IBattleRng rng)
    {
        flow.EnemyAct(rng);
        NativeFinalEntranceAssertions.CompleteOneHpAnnouncement(host, flow);
        ProbeRequirement.Require(flow.State.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Player && hit.Landed && hit.TargetDefeated), "prior action result was not retained until special script");
        NativeFinalEntranceAssertions.CompleteOneHpScript(host, flow);
        NativeFinalEntranceAssertions.CompleteOneHpDamage(host, flow);
        ProbeRequirement.Require(NativeFinalEntranceAssertions.Drive(host, flow, 2, false), "last entrance never swapped");
        ProbeRequirement.Require(flow.State.Kind == 6 && flow.State.Enemies[0]?.Hp == 70 && flow.State.Enemies[2] is null, "third entrance did not finish");
        ProbeRequirement.Require(flow.FinalRecordedTechniqueId == 0 && flow.FinalPresentation != BattleFinalPresentation.CopyAnnouncement, "unrecorded technique opened copy announcement");
    }

    /// <summary>Exercises success and absent-model behavior on the actual host.</summary>
    /// <param name="missing">Whether the incoming fighter's model is absent.</param>
    /// <param name="cancel">Whether the host cancels after the swap.</param>
    private void CheckHostCompletion(bool missing, bool cancel)
    {
        var rng = new BattleAttackProofRng(0);
        var setup = new BattleSetup { Battle = 0x144 };
        bool actual = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_ACTUAL") == "1";
        string dataRoot = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_DATA") ?? throw new InvalidOperationException("DW3_FINAL_PROBE_DATA required");
        using var loader = new BattleDataPackLoader(new DataPackReader(dataRoot));
        var fighters = loader.LoadFighters();
        var enemies = BattleSetupFactory.BuildEnemies(loader.LoadEncounters(), setup.Battle, fighters);
        var first = enemies[0] ?? throw new InvalidOperationException("first enemy missing");
        var second = enemies[1] ?? throw new InvalidOperationException("second enemy missing");
        var third = enemies[2] ?? throw new InvalidOperationException("third enemy missing");
        int player = fighters.DigimonOrdered[0].Id;
        int fighter = second.Fighter;
        int outgoing = actual ? first.Fighter : fighter;
        int last = actual ? third.Fighter : fighter;
        int technique = second.Techs[1];
        setup.Partners[0] = new PartnerSeed { Id = player, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = outgoing, Hp = 1 };
        setup.Enemies[1] = new BattleEnemy { Fighter = missing ? 99999 : fighter, Hp = 80, Techs = [10, technique, 12] };
        setup.Enemies[2] = new BattleEnemy { Fighter = last, Hp = 70 };
        BattleState state = BattleState.InitFighters(setup, player, rng);
        ProbeRequirement.Require(state.Kind == 4, "final battle did not initialize mode 4");
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        var flow = new BattleFlowController();
        flow.Start(state);
        var text = loader.LoadBattleText();
        flow.Text = new BattleTextCatalog(text);
        flow.Techs = loader.LoadTechs().Techs.ToDictionary(pair => pair.Key, pair => BattleSetupFactory.ToTech(pair.Value));
        flow.PlayerBasicTech = flow.Techs[1];
        flow.State.Techs = flow.Techs;
        using var renderer = new BattleRenderer(this, dataRoot);
        renderer.BuildModels(loader.ModelPath(player), loader.ModelPath(outgoing), "player", "enemy", outgoing);
        renderer.SetOpeningCamera();
        var host = new GameHost(flow, text, new BattleItemsData([]), rng);
        host.ConfigureFinalEntranceProof(dataRoot, loader, renderer);
        try
        {
            NativeFinalEntranceAssertions.CompleteLethalAction(host, flow, rng);
            NativeFinalEntranceAssertions.CompleteKnockoutMessage(host, flow);
            bool swapped = NativeFinalEntranceAssertions.Drive(host, flow, 1, cancel);
            bool valid = missing || cancel
                ? flow.FinalEntrance is not null && state.Enemies[0]?.Hp == 0 && state.Enemies[1]?.Hp == 80
                : swapped && flow.FinalEntrance is null && state.Enemies[0]?.Hp == 80;
            ProbeRequirement.Require(valid, "host entrance success/error boundary incorrect");
            if (!missing && !cancel)
            {
                CheckLastEntrance(host, flow, rng);
            }
        }
        finally
        {
            host.Free();
        }
    }
}
