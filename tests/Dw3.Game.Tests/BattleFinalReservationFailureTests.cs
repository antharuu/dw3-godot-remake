using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleFinalReservationFailureTests
{
    [Fact]
    public void ThrowingRngDoesNotLeakPreparationReservation()
    {
        var state = NewState();
        var queue = state.GetTechniqueScheduler();
        Assert.Throws<InvalidOperationException>(() => BattleFinalRestorationAction.Start(state, new ThrowRng(), 1));
        object? reservation = queue.ReserveFinalReactionSlot();
        Assert.NotNull(reservation);
        queue.EndFinalCommit(reservation);
    }

    [Fact]
    public void ReinitializationReleasesOutstandingReservation()
    {
        var state = NewState();
        var queue = state.GetTechniqueScheduler();
        Assert.NotNull(queue.ReserveFinalReactionSlot());
        queue.InitializeOpening(100, 1, 0, new ZeroRng());
        object? reservation = queue.ReserveFinalReactionSlot();
        Assert.NotNull(reservation);
        queue.EndFinalCommit(reservation);
    }

    [Fact]
    public void CommitExceptionAfterDamageIsControlledAndCannotRepeatDamage()
    {
        var accessories = new FaultingAccessories();
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 10000, MaxHp = 10000, Blast = new BattleBlastConfiguration(99, 0, accessories) };
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 1000;
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Strength = 16, BaseStats = stats, Techs = [0, 77, 0] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var tech = new TechData { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 100 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [77] = tech }, PlayerBasicTech = new TechData { Id = 1, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 0 } };
        flow.Start(state);
        Assert.True(flow.Choose(BattleCommand.Attack, 0, rng));
        var context = BattleFinalRestorationAction.Start(state, rng, 1)! with { IsFinalRetaliation = true };
        Assert.NotNull(context.PreparedFinalHit);
        Assert.InRange(context.HitEvents.Single().Damage, 1, 9999);
        flow.StartFinalRetaliation(context);
        var runner = new Dw3Production.BattleSequenceRunner(flow, new EndScript());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        accessories.Arm();
        Assert.Null(Record.Exception(runner.Tick));
        Assert.True(runner.Failure == "final-action-commit-failed", $"failure={runner.Failure} hp={state.ActivePlayerFighter!.Hp} enumerations={accessories.Reads}");
        int hpAfter = state.ActivePlayerFighter.Hp;
        Assert.InRange(hpAfter, 1, 9999);
        runner.Tick();
        Assert.Equal(hpAfter, state.ActivePlayerFighter.Hp);
        Assert.Equal("final-action-commit-failed", runner.Failure);
        runner.Cancel();
        Assert.Equal("final-action-commit-failed", runner.Failure);
        runner.Tick();
        Assert.Equal(hpAfter, state.ActivePlayerFighter.Hp);
        Assert.Equal("final-action-commit-failed", runner.Failure);
    }

    private static BattleState NewState()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Techs = [0, 77, 0] };
        var state = BattleState.InitFighters(setup, 1, new ZeroRng());
        state.Kind = 6;
        state.Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 } };
        return state;
    }

    private sealed class EndScript : Dw3Production.Conversion.IActionScriptProvider
    {
        public Dw3.Data.Battle.BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            new(scriptSelector, [new(Dw3.Data.Battle.BattleActionOpcode.End, [])]);
    }

    private sealed class FaultingAccessories : IReadOnlyList<int>
    {
        private int _remaining = int.MaxValue;

        public int Reads { get; private set; }

        public int Count => 1;

        public int this[int index] => 0;

        public void Arm()
        {
            _remaining = 1;
            Reads = 0;
        }

        public IEnumerator<int> GetEnumerator()
        {
            Reads++;
            if (--_remaining < 0)
            {
                throw new InvalidOperationException("synthetic accessory failure");
            }

            yield return 0;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ThrowRng : IBattleRng
    {
        public int NextValue() => throw new InvalidOperationException("synthetic RNG failure");
    }

    private sealed class ZeroRng : IBattleRng
    {
        public int NextValue() => 0;
    }
}
