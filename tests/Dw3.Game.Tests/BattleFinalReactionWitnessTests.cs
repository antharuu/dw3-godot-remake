using Dw3.Data.Battle;
using Dw3Production.Conversion;
using Dw3Production.Presentation;
using Dw3Production.Simulation;
using Xunit;
using BattleEnemy = Dw3Production.Simulation.BattleEnemy;
using TechData = Dw3Production.Simulation.TechData;

namespace Dw3.Game.Tests;

public sealed class BattleFinalReactionWitnessTests
{
    [Theory]
    [InlineData(0, true, 2)]
    [InlineData(127, false, 4)]
    public void OrdinaryReactionUsesARealResolvedHitOrMiss(int draw, bool landed, int selector)
    {
        var hits = Resolve(new TechData { Accuracy = 64, Power = 1 }, draw);
        Assert.Equal(landed, Assert.Single(hits).Landed);
        var provider = new Provider();
        var playback = Playback(provider);
        Assert.Equal(SequenceAcknowledgement.Applied, playback.Begin(Request(hits, 0)));
        Assert.Equal(selector, provider.LastSelector);
    }

    [Fact]
    public void OrdinaryMultihitUsesFirstAndTerminalResultsFromActualResolution()
    {
        var hits = Resolve(new TechData { Accuracy = 64, Power = 1, Effect = BattleTechniqueEffect.MultiHit, HitCount = 3 }, 127, 0, 0);
        Assert.Equal([false, true, true], hits.Select(hit => hit.Landed));
        var first = new Provider();
        Assert.Equal(SequenceAcknowledgement.Applied, Playback(first).Begin(Request(hits, 5)));
        Assert.Equal(4, first.LastSelector);
        var last = new Provider();
        Assert.Equal(SequenceAcknowledgement.Applied, Playback(last).Begin(Request(hits, 0)));
        Assert.Equal(2, last.LastSelector);
    }

    [Fact]
    public void AuthoredMarkerIsIndependentOfCombatHitsAndDoesNotMaskMissingResource()
    {
        var provider = new Provider { Missing = true };
        var playback = Playback(provider);
        var request = Request([], 0) with { TerminalReaction = BattleReactionMarker.Hit };
        Assert.Throws<FormatException>(() => playback.Begin(request));
        Assert.Equal(2, provider.LastSelector);
        provider.Missing = false;
        Assert.Equal(SequenceAcknowledgement.Applied, playback.Begin(request));
        Assert.Equal(2, provider.LastSelector);
        Assert.Empty(request.HitEvents);
    }

    [Fact]
    public void MissingRealHitWithoutAuthoredMarkerStillFails()
    {
        var provider = new Provider();
        Assert.Throws<FormatException>(() => Playback(provider).Begin(Request([], 0)));
        Assert.Equal(0, provider.LastSelector);
    }

    private static HitDispatchedEvent Request(IReadOnlyList<BattleHitEvent> hits, int dispatch) =>
        new(BattleSide.Player, 1, 2, hits, dispatch);

    private static BattleReactionPlayback Playback(Provider provider) =>
        new(provider, new BattleRendererSequencePlayback(null!, new BattleFighterRoster()));

    private static BattleHitEvent[] Resolve(TechData technique, params int[] draws)
    {
        var stats = new BattleStats { Level = 10 };
        stats.Stats[BattleStat.Attack] = 20;
        stats.Stats[BattleStat.Defense] = 20;
        stats.Stats[BattleStat.Speed] = 100;
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100, Mp = 100, MaxMp = 100, Stats = stats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Mp = 100, Strength = 16, BaseStats = stats };
        var state = BattleState.InitFighters(setup, 1, new SequenceRng(127));
        Assert.True(state.PlayerTechnique(technique, new SequenceRng(draws)));
        return [.. state.LastHitEvents];
    }

    private sealed class SequenceRng(params int[] draws) : IBattleRng
    {
        private readonly Queue<int> _draws = new(draws);

        public int NextValue() => _draws.Count > 0 ? _draws.Dequeue() : 0;
    }

    private sealed class Provider : IActionScriptProvider
    {
        public bool Missing { get; set; }

        public int LastSelector { get; private set; }

        public BattleActionScript? TryLoad(int fighterId, int scriptSelector)
        {
            LastSelector = scriptSelector;
            return Missing ? null : new BattleActionScript(scriptSelector, [new(BattleActionOpcode.End, [])]);
        }
    }
}
