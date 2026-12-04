using Dw3.Data.Battle;
using Dw3Production.Conversion;
using Dw3Production.Simulation;
using Godot;
using BattleEnemy = Dw3Production.Simulation.BattleEnemy;
using TechData = Dw3Production.Simulation.TechData;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Checks the host's fail-stop indication using a synthetic RNG failure.</summary>
public partial class NativeFinalErrorProof : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            Run();
            GD.Print("NATIVE_FINAL_ERROR PASS synthetic-flow headless manual-tick");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_ERROR FAIL {error}");
            GetTree().Quit(1);
        }
    }

    /// <summary>Forces one final enemy preparation error and inspects the actual host node.</summary>
    private static void Run()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Techs = [440, 0, 0] };
        var state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 100000);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        flow.ConfigureFinalScripts(new Scripts());
        var text = new BattleTextData([], [], [], [], [], [], [], new Dictionary<string, BattleTextTemplate>(), new Dictionary<string, int>());
        var host = new GameHost(flow, text, new BattleItemsData([]), new ThrowRng());
        try
        {
            if (host.GetNodeOrNull<Label>("BattleFailureBanner/Message") is not null)
            {
                throw new InvalidOperationException("banner appeared before failure");
            }

            ((IBattleTickHost)host).EnemyAct();
            var banner = host.GetNodeOrNull<Label>("BattleFailureBanner/Message");
            if (flow.FinalNaturalPreparationFailure is null || banner is null || !banner.Visible || string.IsNullOrEmpty(banner.Text))
            {
                throw new InvalidOperationException("host failure banner absent");
            }

            if (flow.State.Outcome != BattleOutcome.None || !ReferenceEquals(state, flow.State))
            {
                throw new InvalidOperationException("host discarded the battle");
            }
        }
        finally
        {
            host.Free();
        }
    }

    /// <summary>Provides a valid synthetic terminal action script.</summary>
    private sealed class Scripts : IActionScriptProvider
    {
        /// <inheritdoc/>
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) => new(scriptSelector, [new(BattleActionOpcode.End, [])]);
    }

    /// <summary>Returns a deterministic zero during setup.</summary>
    private sealed class ConstantRng : IBattleRng
    {
        /// <inheritdoc/>
        public int NextValue() => 0;
    }

    /// <summary>Fails on the first action draw.</summary>
    private sealed class ThrowRng : IBattleRng
    {
        /// <inheritdoc/>
        public int NextValue() => throw new InvalidOperationException("synthetic failure");
    }
}
