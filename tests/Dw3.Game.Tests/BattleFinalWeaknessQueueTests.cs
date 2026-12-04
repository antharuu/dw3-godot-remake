using System.Reflection;
using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleFinalWeaknessQueueTests
{
    [Fact]
    public void ExpiryIsDueAfterThreeThousandAndAccelerationPreservesOtherTurns()
    {
        var queue = new BattleTurnScheduler();
        queue.EnqueueTurn(BattleSide.Player, 6000);
        queue.EnqueueTurn(BattleSide.Enemy, 5000);
        Invoke(queue, "EnqueueFinalWeaknessEnd");
        Assert.Equal(3000, queue.NextDueDelay);
        Assert.Equal("FinalWeaknessEnd", queue.NextKind.ToString());
        Invoke(queue, "ExpediteFinalWeaknessEnd");
        Assert.Equal(1, queue.NextDueDelay);
        Assert.Equal("FinalWeaknessEnd", queue.NextKind.ToString());
        _ = queue.PopNext();
        Assert.Equal(4999, queue.NextDueDelay);
        Assert.Equal(BattleScheduledEventKind.EnemyTurn, queue.NextKind);
    }

    [Fact]
    public void FullQueueDoesNotThrowOrAlterExistingEvents()
    {
        var queue = new BattleTurnScheduler();
        for (int i = 0; i < 99; i++)
        {
            queue.EnqueuePoison(BattleSide.Player, i, 1);
        }

        Assert.Equal(99, queue.Count);
        Assert.Equal(BattleScheduledEventKind.PoisonDamage, queue.NextKind);
        Invoke(queue, "EnqueueFinalWeaknessEnd");
        Assert.Equal(99, queue.Count);
        Assert.Equal(BattleScheduledEventKind.PoisonDamage, queue.NextKind);
        Assert.Equal(1000, queue.NextDueDelay);
    }

    [Fact]
    public void MissingExpiryIsNotCreatedByAcceleration()
    {
        var queue = new BattleTurnScheduler();
        queue.EnqueueTurn(BattleSide.Player, 31);
        Invoke(queue, "ExpediteFinalWeaknessEnd");
        Assert.Equal(1, queue.Count);
        Assert.Equal(31, queue.NextDueDelay);
        Assert.Equal(BattleScheduledEventKind.PlayerTurn, queue.NextKind);
    }

    private static void Invoke(BattleTurnScheduler queue, string method)
    {
        MethodInfo? member = typeof(BattleTurnScheduler).GetMethod(method);
        Assert.NotNull(member);
        _ = member.Invoke(queue, null);
    }
}
