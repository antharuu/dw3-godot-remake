using Dw3Production;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleFinalEntranceHostTests
{
    [Fact]
    public void HostHasAnEntrancePlaybackOwner()
    {
        Assert.NotNull(typeof(GameHost).Assembly.GetType("Dw3Production.BattleFinalEntranceRunner"));
    }
}
