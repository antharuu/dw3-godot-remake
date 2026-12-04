using Dw3Production.Presentation;
using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleImpactStageTests
{
    [Fact]
    public void UnchangedStageIsConsumedButRealStageIsUnavailableWithoutRenderer()
    {
        var playback = new BattleImpactPlayback();
        playback.Begin(new ActionSequenceContext(BattleSide.Player, 1, 2, [], 6) { ScriptStage = -1 });
        Assert.Equal(SequenceAcknowledgement.Applied, playback.Consume(new StageChangeEvent([0, 0, 0, 0])));
        Assert.Equal(SequenceAcknowledgement.Applied, playback.Consume(new StageChangeEvent([0, 56, 0, 0])));
        Assert.Equal(SequenceAcknowledgement.Unavailable, playback.Consume(new StageChangeEvent([0, 3, 0, 0])));
        playback.Begin(new ActionSequenceContext(BattleSide.Player, 1, 2, [], 6) { ScriptStage = 3 });
        Assert.Equal(SequenceAcknowledgement.Unavailable, playback.Consume(new StageChangeEvent([0, 56, 0, 0])));
    }
}
