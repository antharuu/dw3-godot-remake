using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalCopiedDrainTests
{
    [Fact]
    public void DrainStampRejectsMissingActiveCombatantsWithDiagnostic()
    {
        var state = new BattleState { ActiveEnemy = 0, ActivePlayer = 0 };
        var attackerError = Assert.Throws<InvalidOperationException>(() => new BattleFinalDrainStamp(state, null));
        Assert.Equal("final-drain-attacker-unavailable", attackerError.Message);
        state.Enemies[0] = new BattleFighter();
        var targetError = Assert.Throws<InvalidOperationException>(() => new BattleFinalDrainStamp(state, null));
        Assert.Equal("final-drain-target-unavailable", targetError.Message);
        state.Players[0] = new BattleFighter();
        Assert.True(new BattleFinalDrainStamp(state, null).Matches(state));
    }

    [Fact]
    public void NaturalCopiedDrainIsFrozenUntilPlaybackAndHealsOnlyOnce()
    {
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 100;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.ActiveEnemyFighter!.MaxHp = 1000000;
        state.ActiveEnemyFighter.Hp = 100;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.Drain, EffectChance = 127, EffectPower = 64 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed && hit.Damage > 0 && !hit.TargetDefeated);
        int draws = rng.Count;
        Assert.Equal(100, state.ActiveEnemyFighter.Hp);
        runner.Tick();
        Assert.Null(runner.Failure);
        Assert.Equal(100, state.ActiveEnemyFighter.Hp);
        Assert.Equal(draws, rng.Count);
        for (int i = 0; i < 100 && flow.ActionResult?.Page.Key != "drainHp"; i++)
        {
            runner.Tick();
        }

        Assert.Equal("drainHp", flow.ActionResult?.Page.Key);
        Assert.Equal(100 + (hit.FormulaDamage * 64 / 128), state.ActiveEnemyFighter.Hp);
        runner.Cancel();
        runner.Tick();
        Assert.Equal("drainHp", flow.ActionResult?.Page.Key);
        for (int i = 0; i < 30; i++)
        {
            runner.Tick();
        }

        Assert.Equal(100 + (hit.FormulaDamage * 64 / 128), state.ActiveEnemyFighter.Hp);
        Assert.Equal(draws, rng.Count);
    }

    [Fact]
    public void CopiedDrainWaitsUntilDamagePageCloses()
    {
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 100;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.ActiveEnemyFighter!.MaxHp = 1000000;
        state.ActiveEnemyFighter.Hp = 100;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.Drain, EffectChance = 127, EffectPower = 64 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts()) { Confirm = () => false };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed && hit.Damage > 0 && !hit.TargetDefeated);
        runner.Tick();
        Assert.Equal("damage", flow.ActionResult!.Page.Key);
        Assert.Equal(100, state.ActiveEnemyFighter.Hp);
    }

    [Fact]
    public void CopiedDrainDoesNotWakeTargetBeforeItsHealingPage()
    {
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 400;
        var defense = new BattleStats();
        defense.Stats[BattleStat.Defense] = 500;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 500, MaxHp = 500, Stats = defense, Blast = new BattleBlastConfiguration(99, 0, []) };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.ActivePlayerFighter!.Flags |= FighterFlags.Asleep;
        state.ActivePlayerFighter.BlastGauge = 999;
        state.ActivePlayerFighter.Sleep = 0;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.Drain, EffectChance = 127, EffectPower = 64 };
        state.GetTechniqueScheduler().EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 0, 100000);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts()) { Confirm = () => false };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.True(Assert.Single(flow.PendingSequenceContext!.HitEvents).Landed);
        runner.Tick();
        Assert.Equal("damage", flow.ActionResult!.Page.Key);
        Assert.NotEqual(0, state.ActivePlayerFighter.Flags & FighterFlags.Asleep);
        int before = rng.Count;
        runner.Confirm = () => null;
        for (int i = 0; i < 200 && flow.ActionResult?.Page.Key != "drainHp"; i++)
        {
            runner.Tick();
        }

        Assert.Equal("drainHp", flow.ActionResult?.Page.Key);
        Assert.NotEqual(0, state.ActivePlayerFighter.Flags & FighterFlags.Asleep);
        Assert.Equal(before, rng.Count);
        runner.Cancel();
        for (int i = 0; i < 200 && flow.ActionResult?.Page.Key != "wokeUp" && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            runner.Tick();
        }

        Assert.Equal("wokeUp", flow.ActionResult?.Page.Key);
        Assert.Equal(0, state.ActivePlayerFighter.Flags & FighterFlags.Asleep);
        Assert.Equal(999, state.ActivePlayerFighter.BlastGauge);
        Assert.Equal(before + 1, rng.Count);
        runner.Cancel();
        runner.Tick();
        Assert.Equal("wokeUp", flow.ActionResult?.Page.Key);
        Assert.Equal(999, state.ActivePlayerFighter.BlastGauge);
        Assert.Equal(before + 1, rng.Count);
        for (int i = 0; i < 200 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            runner.Tick();
        }

        Assert.Equal(1000, state.ActivePlayerFighter.BlastGauge);
        Assert.Contains(state.GetTechniqueScheduler().CaptureStamp().Events, item => item is { Kind: BattleScheduledEventKind.BlastStart, Side: BattleSide.Player });
    }

    [Fact]
    public void FullQueueKeepsReservationUntilDrainTailAndQueuesBlastOnce()
    {
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 400;
        var defense = new BattleStats();
        defense.Stats[BattleStat.Defense] = 500;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 500, MaxHp = 500, Stats = defense, Blast = new BattleBlastConfiguration(99, 0, []) };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.ActivePlayerFighter!.BlastGauge = 999;
        var queue = state.GetTechniqueScheduler();
        for (int slot = 0; slot < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 100000 + slot);
        }

        var token = queue.ReserveFinalReactionSlot();
        Assert.NotNull(token);
        var tech = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.Drain, EffectChance = 127, EffectPower = 64 };
        var prepared = new BattlePreparedFinalHit(state, tech, rng, reservation: token);
        Assert.True(prepared.Hit.Landed && prepared.Hit.Damage > 0 && !prepared.Hit.TargetDefeated);
        var before = queue.CaptureStamp();
        Assert.True(prepared.Commit(state));
        Assert.Null(queue.ReserveFinalReactionSlot());
        Assert.Equal(999, state.ActivePlayerFighter.BlastGauge);
        Assert.NotNull(prepared.ApplyDrainEvent());
        int draws = rng.Count;
        Assert.True(prepared.FinishDrainTail());
        int finalDraws = rng.Count;
        Assert.True(prepared.FinishDrainTail());
        Assert.Equal(finalDraws, rng.Count);
        Assert.True(finalDraws >= draws);
        Assert.Equal(1000, state.ActivePlayerFighter.BlastGauge);
        var after = queue.CaptureStamp();
        Assert.Equal(100, after.Count);
        Assert.Contains(after.Events, item => item is { Kind: BattleScheduledEventKind.BlastStart, Side: BattleSide.Player });
        for (int slot = 0; slot < 99; slot++)
        {
            Assert.Equal(before.Events[slot], after.Events[slot]);
            Assert.Equal(before.Generations[slot], after.Generations[slot]);
        }
    }

    [Theory]
    [InlineData("attackerHp")]
    [InlineData("attackerMax")]
    [InlineData("targetHp")]
    [InlineData("targetFlags")]
    [InlineData("queue")]
    [InlineData("healedQueue")]
    [InlineData("healedAttackerHp")]
    public void ChangedStateBeforeDrainPageFailsClosed(string mutation)
    {
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 100;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.ActiveEnemyFighter!.MaxHp = 1000000;
        state.ActiveEnemyFighter.Hp = 100;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.Drain, EffectChance = 127, EffectPower = 64 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts()) { Confirm = () => false };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.True(Assert.Single(flow.PendingSequenceContext!.HitEvents).Landed);
        runner.Tick();
        Assert.Equal("damage", flow.ActionResult!.Page.Key);
        if (mutation.StartsWith("healed", StringComparison.Ordinal))
        {
            runner.Confirm = () => null;
            for (int i = 0; i < 100 && flow.ActionResult?.Page.Key != "drainHp"; i++)
            {
                runner.Tick();
            }

            Assert.Equal("drainHp", flow.ActionResult?.Page.Key);
            runner.Confirm = () => false;
        }

        switch (mutation)
        {
            case "healedAttackerHp": state.ActiveEnemyFighter.Hp++; break;
            case "healedQueue": state.GetTechniqueScheduler().EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, 2, 100000); break;
            case "attackerHp": state.ActiveEnemyFighter.Hp++; break;
            case "attackerMax": state.ActiveEnemyFighter.MaxHp--; break;
            case "targetHp": state.ActivePlayerFighter!.Hp--; break;
            case "targetFlags": state.ActivePlayerFighter!.Flags |= FighterFlags.Asleep; break;
            case "queue": state.GetTechniqueScheduler().EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, 2, 100000); break;
        }

        int hp = state.ActiveEnemyFighter.Hp;
        int draws = rng.Count;
        var stamp = state.GetTechniqueScheduler().CaptureStamp();
        runner.Confirm = () => null;
        for (int i = 0; i < 200 && runner.Failure is null && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            runner.Tick();
        }

        Assert.Equal("final-action-commit-failed", runner.Failure);
        Assert.Equal(hp, state.ActiveEnemyFighter.Hp);
        Assert.Equal(draws, rng.Count);
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
        Assert.True(state.GetTechniqueScheduler().MatchesStamp(stamp));
        runner.Cancel();
        runner.Tick();
        Assert.Equal("final-action-commit-failed", runner.Failure);
        Assert.Equal(hp, state.ActiveEnemyFighter.Hp);
        Assert.Equal(draws, rng.Count);
    }

    [Theory]
    [InlineData(0, 40, 1000000, 100, false, false)]
    [InlineData(128, 0, 1000000, 100, true, false)]
    [InlineData(128, 40, 1, 100, true, true)]
    [InlineData(128, 40, 1000000, 1000, true, false)]
    public void DrainBoundariesHaveExpectedHealAndPage(int accuracy, int power, int targetHp, int attackerHp, bool landed, bool defeated)
    {
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 100;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = targetHp, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.ActiveEnemyFighter!.Hp = attackerHp;
        var tech = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = accuracy, Power = power, Effect = BattleTechniqueEffect.Drain, EffectChance = 127, EffectPower = 64 };
        rng.Value = landed ? 0 : 127;
        var prepared = new BattlePreparedFinalHit(state, tech, rng);
        Assert.Equal(landed, prepared.Hit.Landed);
        Assert.Equal(defeated, prepared.Hit.TargetDefeated);
        if (power == 0)
        {
            Assert.Equal(0, prepared.Hit.FormulaDamage);
        }

        Assert.True(prepared.Commit(state));
        int draws = rng.Count;
        var page = prepared.ApplyDrainEvent();
        if (landed && !defeated)
        {
            int expected = Math.Min(1000 - attackerHp, prepared.Hit.FormulaDamage * 64 / 128);
            Assert.Equal("drainHp", page!.Key);
            Assert.Equal(expected, Assert.Single(page.Numbers));
            Assert.Equal(attackerHp + expected, state.ActiveEnemyFighter.Hp);
        }
        else
        {
            Assert.Null(page);
            Assert.Equal(attackerHp, state.ActiveEnemyFighter.Hp);
        }

        Assert.True(prepared.FinishDrainTail());
        Assert.Equal(draws, rng.Count);
    }

    private sealed class TestRng : IBattleRng
    {
        public int Count { get; private set; }

        public int Value { get; set; }

        public int NextValue()
        {
            Count++;
            return Value;
        }
    }

    private sealed class Scripts : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            new(scriptSelector, [new(BattleActionOpcode.End, [])]);
    }
}
