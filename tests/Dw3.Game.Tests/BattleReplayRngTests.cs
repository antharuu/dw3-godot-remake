using Dw3Production.Diagnostics.Battle;
using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

/// <summary>Verifies ordered RNG tracing used by deterministic battle replays.</summary>
public sealed class BattleReplayRngTests
{
    /// <summary>Records every delegated draw with its stable order and value.</summary>
    [Fact]
    public void NextValueRecordsOrderedDraws()
    {
        var replay = new BattleReplayRng(new FixedBattleRng(7, 11));

        Assert.Equal(7, replay.NextValue());
        Assert.Equal(11, replay.NextValue());

        Assert.Collection(
            replay.Draws,
            first => Assert.Equal(new BattleReplayDraw(0, 7), first),
            second => Assert.Equal(new BattleReplayDraw(1, 11), second));
    }

    /// <summary>Repeating a seed records the same ordered camera draws.</summary>
    [Fact]
    public void CameraDrawsRepeatWithTheSameSeed()
    {
        var first = new BattleReplayShotCameraRng(42);
        var second = new BattleReplayShotCameraRng(42);
        for (int i = 0; i < 8; i++)
        {
            Assert.Equal(first.NextRoll(), second.NextRoll());
        }

        Assert.Equal(8, first.Draws.Count);
        Assert.Equal<BattleReplayDraw>(first.Draws, second.Draws);
    }

    private sealed class FixedBattleRng(params int[] values) : IBattleRng
    {
        private readonly Queue<int> _values = new(values);

        public int NextValue() => _values.Dequeue();
    }
}
