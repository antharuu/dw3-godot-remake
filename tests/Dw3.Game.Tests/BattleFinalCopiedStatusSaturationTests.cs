using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleFinalCopiedStatusSaturationTests
{
    [Theory]
    [InlineData(BattleTechniqueEffect.Poison, FighterFlags.Poisoned, BattleScheduledEventKind.PoisonDamage, true)]
    [InlineData(BattleTechniqueEffect.Confusion, FighterFlags.Confused, BattleScheduledEventKind.ConfusionEnd, true)]
    [InlineData(BattleTechniqueEffect.Sleep, FighterFlags.Asleep, BattleScheduledEventKind.SleepEnd, false)]
    public void FullQueueCommitsStatusAndApplicableBlastOnce(int effect, int flag, BattleScheduledEventKind eventKind, bool blast)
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
        var target = state.ActivePlayerFighter!;
        target.BlastGauge = 999;
        var queue = state.GetTechniqueScheduler();
        for (int slot = 0; slot < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 100000 + slot);
        }

        var token = queue.ReserveFinalReactionSlot();
        Assert.NotNull(token);
        var tech = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = effect, EffectChance = 127, EffectPower = 40 };
        var prepared = new BattlePreparedFinalHit(state, tech, rng, reservation: token);
        Assert.True(prepared.Hit.Landed && prepared.Hit.Damage > 0 && !prepared.Hit.TargetDefeated);
        Assert.Equal(40, prepared.Hit.StatusStrength);
        Assert.True(BattleBlastGaugeRules.ComputeGain(prepared.Hit.Damage, target.MaxHp) > 0);
        var before = queue.CaptureStamp();
        int draws = rng.Count;
        Assert.True(prepared.Commit(state));
        int hpAfter = target.Hp;
        int drawsAfter = rng.Count;
        Assert.True(prepared.Commit(state));
        Assert.Equal(hpAfter, target.Hp);
        Assert.Equal(drawsAfter, rng.Count);
        Assert.Equal(draws + (effect == BattleTechniqueEffect.Poison ? 0 : 1), drawsAfter);
        Assert.Equal(blast ? 1000 : 999, target.BlastGauge);
        Assert.NotEqual(0, target.Flags & flag);
        var after = queue.CaptureStamp();
        Assert.Equal(blast ? 101 : 100, after.Count);
        Assert.Contains(after.Events, item => item?.Kind == eventKind && item?.Side == BattleSide.Player);
        Assert.Equal(blast, after.Events.Any(item => item is { Kind: BattleScheduledEventKind.BlastStart, Side: BattleSide.Player }));
        for (int slot = 0; slot < 99; slot++)
        {
            Assert.Equal(before.Events[slot], after.Events[slot]);
            Assert.Equal(before.Generations[slot], after.Generations[slot]);
        }
    }

    private sealed class TestRng : IBattleRng
    {
        public int Count { get; private set; }

        public int NextValue()
        {
            Count++;
            return 0;
        }
    }
}
