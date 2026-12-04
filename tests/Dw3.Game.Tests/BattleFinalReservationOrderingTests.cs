using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleFinalReservationOrderingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReservedSlotPreservesTieOrderAndCanBeReused(bool tieWithTurn)
    {
        var queue = new BattleTurnScheduler();
        object token = Assert.IsType<object>(queue.ReserveFinalReactionSlot());
        queue.EnqueueTurn(BattleSide.Player, tieWithTurn ? 0 : 10);
        for (int slot = 0; slot < 98; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, !tieWithTurn && slot == 0 ? 0 : 1000 + slot);
        }

        var before = queue.CaptureStamp();
        Assert.Equal(99, before.Count);
        queue.BeginFinalCommit(token);
        queue.EnqueueControlExpiry(BattleScheduledEventKind.BlastStart, BattleSide.Player, 0, 0);
        queue.EndFinalCommit(token);
        var inserted = queue.CaptureStamp();
        Assert.Equal(100, inserted.Count);
        Assert.Equal(BattleScheduledEventKind.BlastStart, inserted.Events[99]!.Value.Kind);
        Assert.Equal(1, inserted.Generations[99]);
        for (int slot = 0; slot < 99; slot++)
        {
            Assert.Equal(before.Events[slot], inserted.Events[slot]);
            Assert.Equal(before.Generations[slot], inserted.Generations[slot]);
        }

        Assert.Equal(tieWithTurn ? BattleScheduledEventKind.BlastStart : BattleScheduledEventKind.SleepEnd, queue.PopNext().Kind);
        if (!tieWithTurn)
        {
            Assert.Equal(BattleScheduledEventKind.BlastStart, queue.PopNext().Kind);
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, 200, 1500);
        }

        Assert.Equal(99, queue.Count);
        object again = Assert.IsType<object>(queue.ReserveFinalReactionSlot());
        queue.BeginFinalCommit(again);
        queue.EnqueueControlExpiry(BattleScheduledEventKind.BlastStart, BattleSide.Player, 0, 0);
        queue.EndFinalCommit(again);
        var reused = queue.CaptureStamp();
        Assert.Equal(100, reused.Count);
        Assert.Equal(BattleScheduledEventKind.BlastStart, reused.Events[99]!.Value.Kind);
        Assert.Equal(2, reused.Generations[99]);
    }
}
