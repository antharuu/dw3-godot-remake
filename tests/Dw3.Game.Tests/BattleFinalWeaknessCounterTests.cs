using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleFinalWeaknessCounterTests
{
    [Fact]
    public void ThreeNonzeroActionsTriggerOnceAndWaitForTheRestoringAttack()
    {
        var weakness = new BattleFinalWeaknessCounter();
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, 12));
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, 0));
        Assert.False(weakness.RecordAttack(6, BattleSide.Enemy, 12));
        Assert.False(weakness.RecordAttack(0, BattleSide.Player, 12));
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, 2));
        Assert.True(weakness.RecordAttack(6, BattleSide.Player, 3));
        Assert.True(weakness.Weakened);
        Assert.True(weakness.ExpiryPending);
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, 12));
        Assert.False(weakness.RestoringAttackStarted());
        Assert.True(weakness.ExpiryDispatched());
        Assert.True(weakness.Weakened);
        Assert.False(weakness.ExpiryPending);
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, 12));
        Assert.True(weakness.RestoringAttackStarted());
        Assert.False(weakness.Weakened);
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, 1));
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, 1));
        Assert.True(weakness.RecordAttack(6, BattleSide.Player, 1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void SourceCountsNonzeroSignedDamage(int damage)
    {
        var weakness = new BattleFinalWeaknessCounter();
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, damage));
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, damage));
        Assert.True(weakness.RecordAttack(6, BattleSide.Player, damage));
    }

    [Fact]
    public void NonzeroDamageIsCountedPerActionRatherThanPerHit()
    {
        var weakness = new BattleFinalWeaknessCounter();
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, 300));
        Assert.False(weakness.RecordAttack(6, BattleSide.Player, 1));
        Assert.True(weakness.RecordAttack(6, BattleSide.Player, 1));
    }
}
