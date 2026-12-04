using Dw3Production.Conversion;
using Dw3Production.Diagnostics.Field;
using Dw3Production.Simulation;
using Godot;
using BattleEnemy = Dw3Production.Simulation.BattleEnemy;
using TechData = Dw3Production.Simulation.TechData;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Exercises the real three-page pair menu with a synthetic final encounter.</summary>
public partial class NativeFinalPairRetaliationProof : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            Run();
            GD.Print("NATIVE_FINAL_PAIR_RETALIATION PASS input=synthetic-host-callback menu=three-pages");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_PAIR_RETALIATION FAIL {error}");
            GetTree().Quit(1);
        }
    }

    /// <summary>Drives pair selection and verifies the frozen reaction in the production flow.</summary>
    private static void Run()
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Speed] = 100;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 10, Hp = 1000, MaxHp = 1000, Mp = 50, MaxMp = 50, Stats = stats };
        setup.Partners[1] = new PartnerSeed { Id = 20, Hp = 1000, MaxHp = 1000, Mp = 50, MaxMp = 50, Stats = stats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 30, Hp = 1000, Techs = [440, 77, 0] };
        var state = BattleState.InitFighters(setup, 10, new BattleAttackProofRng(0));
        state.Kind = 6;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var flow = new BattleFlowController
        {
            PairTechniquesByForm = new Dictionary<int, PairTechniqueDefinition> { [10] = new(42, 99) },
            NameIds = new Dictionary<int, int> { [20] = 99 },
            Techs = new Dictionary<int, TechData> { [42] = new() { Id = 42, Accuracy = 0, Power = 40, Mp = 7, Script = 11, Icon = BattleConst.TechPhysical } },
        };
        flow.Start(state);
        var text = new BattleTextData([], [], [], [], [], [], [], new Dictionary<string, BattleTextTemplate>(), new Dictionary<string, int>());
        using var session = new NativeMenuSession(flow, text, new BattleItemsData([]));
        NativeMenuCommandsProof.Select(session, 3);
        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.Switch, "switch page missing");
        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.SwitchIn, "form page missing");
        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.PairSwitch, "pair page missing");
        session.Tap(Key.Down);
        ProbeRequirement.Require(session.Menu.Cursor == 1 && session.Menu.CanConfirm, "pair choice unavailable");
        session.Tap(Key.Enter);
        var context = flow.PendingSequenceContext ?? throw new InvalidOperationException("pair sequence missing");
        ProbeRequirement.Require(state.ActivePlayer == 1 && context.HitEvents.Any(hit => !hit.Landed), "pair did not miss and switch");
        ProbeRequirement.Require(context.FinalRetaliation is not null && session.Rng.Count > 0, "pair reaction or action stream missing");
    }
}
