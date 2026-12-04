using Dw3.Data;
using Dw3Production.Conversion;
using Dw3Production.Diagnostics.Field;
using Dw3Production.Presentation;
using Dw3Production.Simulation;
using Godot;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Calibrates the production Host victory-audio branch with a forced terminal state.</summary>
public partial class NativeFinalVictoryAudioProof : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            Run(0, 1);
            Run(6, 0);
            GD.Print("NATIVE_FINAL_VICTORY_AUDIO PASS outcome=synthetic host=real renderer=real pack=25");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_VICTORY_AUDIO FAIL {error}");
            GetTree().Quit(1);
        }
    }

    /// <summary>Forces a win and invokes the actual Host settlement and renderer audio.</summary>
    /// <param name="kind">Battle mode to compare.</param>
    /// <param name="expected">Expected physical victory track starts.</param>
    private void Run(int kind, int expected)
    {
        string root = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_DATA") ?? throw new InvalidOperationException("pack root missing");
        using var loader = new BattleDataPackLoader(new DataPackReader(root));
        var fighters = loader.LoadFighters();
        var enemy = BattleSetupFactory.BuildEnemies(loader.LoadEncounters(), 0x144, fighters)[2] ?? throw new InvalidOperationException("enemy missing");
        int playerId = fighters.DigimonOrdered[0].Id;
        var setup = new BattleSetup { Battle = kind == 6 ? 0x144 : 0x143 };
        setup.Partners[0] = new PartnerSeed { Id = playerId, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = enemy;
        var rng = new LinearCongruentialRng(12345);
        var state = BattleState.InitFighters(setup, playerId, rng);
        state.Kind = kind;
        var text = loader.LoadBattleText();
        var flow = new BattleFlowController { Text = new BattleTextCatalog(text) };
        flow.Start(state);
        using var renderer = new BattleRenderer(this, root);
        renderer.BuildModels(loader.ModelPath(playerId), loader.ModelPath(enemy.Fighter), "player", "enemy", enemy.Fighter);
        renderer.SetOpeningCamera();
        var host = new GameHost(flow, text, new BattleItemsData([]), rng);
        host.ConfigureFinalEntranceProof(root, loader, renderer);
        try
        {
            flow.EndBattle(BattleOutcome.Won);
            host.ResolveVictoryForProof(loader, flow);
            ProbeRequirement.Require(renderer.VictoryAudioStarts == expected, "victory track start count incorrect");
            ProbeRequirement.Require(host.FinalViewForProof() is not null, "production battle view missing");
            GD.Print($"NATIVE_FINAL_VICTORY_AUDIO kind={kind} starts={renderer.VictoryAudioStarts} forced_outcome=True");
        }
        finally
        {
            host.Free();
        }
    }
}
