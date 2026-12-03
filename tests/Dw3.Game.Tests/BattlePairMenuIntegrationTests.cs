using Dw3Production.Simulation;
using Xunit;
using BattleTextLine = Dw3Production.Conversion.BattleTextLine;

namespace Dw3.Game.Tests;

/// <summary>Verifies that the pair-menu consumer resolves its configured relation through the battle flow.</summary>
public sealed class BattlePairMenuIntegrationTests
{
    /// <summary>Choosing a configured pair through the flow debits both partners, damages the target and activates the incoming partner.</summary>
    [Fact]
    public void ChoosePairTechnique_ConfiguredRelation_ResolvesThroughFlow()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = Seed(386, 500, 500);
        setup.Partners[1] = Seed(374, 500, 500);
        setup.Enemies[0] = new BattleEnemy { Fighter = 99, Hp = 99999, Mp = 0, Strength = 16, BaseStats = Stats(1) };
        var flow = new BattleFlowController
        {
            PairTechniquesByForm = new Dictionary<int, PairTechniqueDefinition> { [386] = new(432, 74) },
            NameIds = new Dictionary<int, int> { [374] = 74 },
            Techs = new Dictionary<int, TechData> { [432] = new TechData { Accuracy = 128, Power = 50, Mp = 80 } },
        };
        flow.Start(BattleState.InitFighters(setup, 386, new ZeroRng()));
        BattleFighter enemy = Assert.IsType<BattleFighter>(flow.State.ActiveEnemyFighter);
        int enemyHp = enemy.Hp;

        bool spent = flow.ChoosePairTechnique(1, new ZeroRng());

        Assert.True(spent);
        Assert.Equal(420, flow.State.Players[0]?.Mp);
        Assert.Equal(420, flow.State.Players[1]?.Mp);
        Assert.True(enemy.Hp < enemyHp);
        Assert.Equal(1, flow.State.ActivePlayer);
        Assert.True(flow.State.Fought[1]);
    }

    [Fact]
    public void ChoosePairTechnique_DoubleMagicWithoutDamageEntriesIsNotSelectableOrExecuted()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = Seed(386, 500, 500);
        setup.Partners[1] = Seed(374, 500, 500);
        setup.Enemies[0] = new BattleEnemy { Fighter = 99, Hp = 99999, Mp = 0, Strength = 16, BaseStats = Stats(1) };
        var flow = new BattleFlowController
        {
            PairTechniquesByForm = new Dictionary<int, PairTechniqueDefinition> { [386] = new(432, 74) },
            NameIds = new Dictionary<int, int> { [374] = 74 },
            Techs = new Dictionary<int, TechData> { [432] = new TechData { Icon = BattleConst.TechMagic, Accuracy = 128, Mp = 80, Effect = BattleTechniqueEffect.DoubleMagic } },
        };
        flow.Start(BattleState.InitFighters(setup, 386, new ZeroRng()));
        Assert.False(flow.CanChoosePairTechnique(1));
        Assert.False(flow.ChoosePairTechnique(1, new ZeroRng()));
        Assert.Equal(500, flow.State.Players[0]!.Mp);
        Assert.Equal(500, flow.State.Players[1]!.Mp);
        Assert.Equal(BattleFlowPhase.PlayerCommand, flow.Phase);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChoosePairTechnique_ParalysisConsumesTurnBeforeMpOrHits(bool losesTurn)
    {
        var setup = new BattleSetup();
        setup.Partners[0] = Seed(386, 500, 500);
        setup.Partners[1] = Seed(374, 500, 500);
        setup.Enemies[0] = new BattleEnemy { Fighter = 99, Hp = 99999, Strength = 16, BaseStats = Stats(1) };
        var flow = new BattleFlowController
        {
            PairTechniquesByForm = new Dictionary<int, PairTechniqueDefinition> { [386] = new(432, 74) },
            NameIds = new Dictionary<int, int> { [374] = 74 },
            Techs = new Dictionary<int, TechData> { [432] = new TechData { Accuracy = 128, Power = 50, Mp = 80, Script = 11 } },
        };
        flow.Start(BattleState.InitFighters(setup, 386, new ZeroRng()));
        flow.State.Players[0]!.Flags |= FighterFlags.Paralyzed;
        flow.State.Players[0]!.Paralysis = 127;
        var rng = new TraceRng(losesTurn ? 0 : 127);
        Assert.False(flow.ChoosePairTechnique(2, rng));
        Assert.Empty(rng.Draws);
        Assert.Equal(500, flow.State.Players[0]!.Mp);
        Assert.True(flow.ChoosePairTechnique(1, rng));
        Assert.Equal(losesTurn ? 500 : 420, flow.State.Players[0]!.Mp);
        Assert.Equal(losesTurn ? 500 : 420, flow.State.Players[1]!.Mp);
        Assert.Equal(losesTurn, flow.State.Enemies[0]!.Hp == 99999);
        Assert.Equal(losesTurn ? 0 : 1, flow.State.ActivePlayer);
        Assert.Equal(!losesTurn, flow.PendingSequenceContext is not null);
        Assert.NotEmpty(rng.Draws);
        Assert.Equal(losesTurn ? 0 : 127, rng.Draws[0]);
        Assert.NotEqual(BattleFlowPhase.PlayerCommand, flow.Phase);
    }

    [Fact]
    public void ChooseScriptedPair_LethalWithReserve_FreezesOriginalContextAndRosterUntilCompletion()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = Seed(386, 500, 500);
        setup.Partners[1] = Seed(374, 500, 500);
        setup.Enemies[0] = new BattleEnemy { Fighter = 99, Hp = 1, Strength = 16, BaseStats = Stats(1) };
        setup.Enemies[1] = new BattleEnemy { Fighter = 100, Hp = 100, Strength = 16, BaseStats = Stats(1) };
        var flow = new BattleFlowController
        {
            PairTechniquesByForm = new Dictionary<int, PairTechniqueDefinition> { [386] = new(432, 74) },
            NameIds = new Dictionary<int, int> { [374] = 74 },
            Techs = new Dictionary<int, TechData> { [432] = new TechData { Id = 432, Accuracy = 128, Power = 50, Mp = 80, Script = 11, ScriptStage = 1 } },
        };
        flow.Start(BattleState.InitFighters(setup, 386, new ZeroRng()));
        Assert.True(flow.ChoosePairTechnique(1, new ZeroRng()));
        Assert.Equal(420, flow.State.Players[0]!.Mp);
        Assert.Equal(420, flow.State.Players[1]!.Mp);
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
        var context = Assert.IsType<ActionSequenceContext>(flow.PendingSequenceContext);
        Assert.Equal(386, context.AttackerId);
        Assert.Equal(99, context.TargetId);
        Assert.Equal(11, context.ScriptSelector);
        Assert.True(Assert.Single(context.HitEvents).TargetDefeated);
        Assert.Equal(386, flow.SequencePresentation.Players[0].Id);
        Assert.True(flow.SequencePresentation.Players[0].Active);
        Assert.Equal(99, flow.SequencePresentation.Enemies[0].Id);
        Assert.True(flow.SequencePresentation.Enemies[0].Active);
        Assert.Equal(0, flow.State.Enemies[0]!.Hp);
        var menu = new BattleMenuView(BattleMenuKind.Root, 0, 0, 6, 1, [], null, null, null);
        var before = BattleViewBuilder.Build(flow, menu, null, _ => BattleTextLine.Missing);
        Assert.True(before.Players[0].Active);
        Assert.Equal(1, before.Enemies[0].Hp);
        Assert.True(flow.BeginActionResult(context));
        var during = BattleViewBuilder.Build(flow, menu, null, _ => BattleTextLine.Missing);
        Assert.True(during.Players[0].Active);
        Assert.False(during.Players[1].Active);
        Assert.True(during.Enemies[0].Active);
        Assert.Equal(0, during.Enemies[0].Hp);
        flow.CompleteActionSequence();
        var after = BattleViewBuilder.Build(flow, menu, null, _ => BattleTextLine.Missing);
        Assert.True(after.Players[1].Active);
        Assert.True(after.Enemies[1].Active);
        Assert.Equal(1, flow.State.ActiveEnemy);
    }

    [Fact]
    public void ChoosePairTechnique_LethalWithReserve_CurrentFlowHasNoFrozenSequence()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = Seed(386, 500, 500);
        setup.Partners[1] = Seed(374, 500, 500);
        setup.Enemies[0] = new BattleEnemy { Fighter = 99, Hp = 1, Strength = 16, BaseStats = Stats(1) };
        setup.Enemies[1] = new BattleEnemy { Fighter = 100, Hp = 100, Strength = 16, BaseStats = Stats(1) };
        var flow = new BattleFlowController
        {
            PairTechniquesByForm = new Dictionary<int, PairTechniqueDefinition> { [386] = new(432, 74) },
            NameIds = new Dictionary<int, int> { [374] = 74 },
            Techs = new Dictionary<int, TechData> { [432] = new TechData { Id = 432, Accuracy = 128, Power = 50, Mp = 80, ScriptStage = 1 } },
        };
        flow.Start(BattleState.InitFighters(setup, 386, new ZeroRng()));
        Assert.Equal(0, flow.State.ActiveEnemy);
        Assert.Equal(0, flow.State.ActivePlayer);
        Assert.True(flow.ChoosePairTechnique(1, new ZeroRng()));
        Assert.Equal(0, flow.State.Enemies[0]!.Hp);
        Assert.Null(flow.PendingSequenceContext);
        Assert.NotEqual(BattleFlowPhase.ActionSequence, flow.Phase);
        Assert.Equal(1, flow.State.ActivePlayer);
        Assert.Equal(1, flow.State.ActiveEnemy);
    }

    [Theory]
    [InlineData(128, 99999, true, false, "damage", 0)]
    [InlineData(0, 99999, false, false, "missed", 0)]
    [InlineData(128, 1, true, true, "damage", 0)]
    [InlineData(128, 99999, true, true, "", BattleTechniqueEffect.KnockOut)]
    public void ScriptedPair_RuntimeFreezesRosterHitsAndResultPages(int accuracy, int enemyHp, bool landed, bool defeated, string pageKey, int effect)
    {
        var setup = new BattleSetup();
        setup.Partners[0] = Seed(386, 500, 500);
        setup.Partners[1] = Seed(374, 500, 500);
        setup.Enemies[0] = new BattleEnemy { Fighter = 99, Hp = enemyHp, Strength = 16, BaseStats = Stats(1) };
        setup.Enemies[1] = new BattleEnemy { Fighter = 100, Hp = 100, Strength = 16, BaseStats = Stats(1) };
        var flow = new BattleFlowController
        {
            PairTechniquesByForm = new Dictionary<int, PairTechniqueDefinition> { [386] = new(432, 74) },
            NameIds = new Dictionary<int, int> { [374] = 74 },
            Techs = new Dictionary<int, TechData> { [432] = new TechData { Id = 432, Accuracy = accuracy, Power = 50, Mp = 80, Script = 11, ScriptStage = 1, Effect = effect, EffectChance = 127 } },
        };
        flow.Start(BattleState.InitFighters(setup, 386, new ZeroRng()));
        var rng = new TraceRng();
        Assert.True(flow.ChoosePairTechnique(1, rng));
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
        Assert.Equal(420, flow.State.Players[0]!.Mp);
        Assert.Equal(420, flow.State.Players[1]!.Mp);
        Assert.Equal(500, flow.SequencePresentation.Players[0].Mp);
        Assert.Equal(500, flow.SequencePresentation.Players[1].Mp);
        Assert.True(flow.SequencePresentation.Players[0].Active);
        Assert.False(flow.SequencePresentation.Players[1].Active);
        Assert.Equal(enemyHp, flow.SequencePresentation.Enemies[0].Hp);
        Assert.True(flow.SequencePresentation.Enemies[0].Active);
        Assert.False(flow.SequencePresentation.Enemies[1].Active);
        ActionSequenceContext context = Assert.IsType<ActionSequenceContext>(flow.PendingSequenceContext);
        Assert.Equal(386, context.AttackerId);
        Assert.Equal(99, context.TargetId);
        Assert.Equal(11, context.ScriptSelector);
        BattleHitEvent hit = Assert.Single(context.HitEvents);
        Assert.Equal(landed, hit.Landed);
        Assert.Equal(defeated, hit.TargetDefeated);
        Assert.NotEmpty(rng.Draws);
        Assert.Equal(0, rng.Draws[0]);
        Assert.Equal(Enumerable.Range(0, rng.Draws.Count).Select(i => i * 7), rng.Draws);
        int draws = rng.Draws.Count;
        IReadOnlyList<BattleActionResultPage> pages = BattleActionResultPages.Build(context);
        if (effect == BattleTechniqueEffect.KnockOut)
        {
            Assert.True(hit.KnockOutApplied);
            Assert.Empty(pages);
        }
        else
        {
            BattleActionResultPage page = Assert.Single(pages);
            Assert.Equal(pageKey, page.Key);
            Assert.Equal(BattleSide.Enemy, page.TargetSide);
            Assert.Equal(99, page.TargetId);
            Assert.Equal(landed ? hit.FormulaDamage : 0, page.Amount);
        }

        Assert.Equal(draws, rng.Draws.Count);
        flow.CompleteActionSequence();
        Assert.Equal(draws, rng.Draws.Count);
        Assert.Equal(defeated ? 1 : 0, flow.State.ActiveEnemy);
    }

    /// <summary>Builds a living partner seed with deterministic resolved statistics.</summary>
    private static PartnerSeed Seed(int id, int hp, int mp) => new()
    {
        Id = id,
        Hp = hp,
        MaxHp = hp,
        Mp = mp,
        MaxMp = mp,
        Stats = Stats(100),
    };

    /// <summary>Builds the minimum combat statistics required by the deterministic fixture.</summary>
    private static BattleStats Stats(int value)
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = value;
        stats.Stats[BattleStat.Defense] = value;
        stats.Stats[BattleStat.Speed] = value;
        return stats;
    }

    private sealed class TraceRng(int first = 0) : IBattleRng
    {
        public List<int> Draws { get; } = [];

        public int NextValue()
        {
            int value = (first + (Draws.Count * 7)) % 128;
            Draws.Add(value);
            return value;
        }
    }

    /// <summary>Provides deterministic zero rolls for the fixture.</summary>
    private sealed class ZeroRng : IBattleRng
    {
        /// <inheritdoc/>
        public int NextValue() => 0;
    }
}
