using Dw3Production.Conversion;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleFinalCopyMessageTests
{
    [Theory]
    [InlineData(31, 41, 51)]
    [InlineData(61, 71, 81)]
    public void AnnouncementUsesSelectedLanguageTablesAndTechnique(int first, int template, int technique)
    {
        var menu = Enumerable.Range(0, 141).Select(_ => (IReadOnlyList<TextToken>)[]).ToArray();
        var names = Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<TextToken>)[]).ToArray();
        menu[0x8C] = [new TextToken("g", first, 0, [])];
        menu[9] = [new TextToken("c", 0, 5, [1]), new TextToken("g", template, 0, [])];
        names[2] = [new TextToken("g", technique, 0, [])];
        var data = new BattleTextData(menu, [], names, [], [], [], [], new Dictionary<string, BattleTextTemplate>(), new Dictionary<string, int>());

        BattleTextLine line = new BattleTextCatalog(data).FinalCopyAnnouncement(2);

        Assert.Equal(menu[0x8C], line.Tokens);
        var second = Assert.IsType<BattleTextLine>(line.Second);
        Assert.Equal(menu[9], second.Tokens);
        Assert.Equal(names[2], Assert.Single(second.Substitutions));
        Assert.Equal(22, line.Type);
    }

    [Fact]
    public void MissingTablesOrTechniqueReturnMissingSentinel()
    {
        var data = new BattleTextData([], [], [], [], [], [], [], new Dictionary<string, BattleTextTemplate>(), new Dictionary<string, int>());
        Assert.Same(BattleTextLine.Missing, new BattleTextCatalog(data).FinalCopyAnnouncement(7));
    }
}
