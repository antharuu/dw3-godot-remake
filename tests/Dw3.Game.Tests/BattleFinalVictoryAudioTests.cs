using Dw3Production;
using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleFinalVictoryAudioTests
{
    [Theory]
    [InlineData(6, false)]
    [InlineData(5, true)]
    [InlineData(0, true)]
    public void VictoryHostAudioSelectsJingleForOrdinaryButNotFinalPhase(int kind, bool expected)
    {
        var flow = new BattleFlowController();
        var state = new BattleState { Kind = kind };
        flow.Start(state);
        flow.EndBattle(BattleOutcome.Won);
        int plays = 0;
        BattleVictoryAudio.Play(flow, () => plays++);
        Assert.Equal(expected ? 1 : 0, plays);
    }
}
