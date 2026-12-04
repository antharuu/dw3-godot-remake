using System.Reflection;
using Dw3.Data.Battle;
using Dw3Production.Conversion;
using Dw3Production.Simulation;
using Microsoft.Data.Sqlite;
using Xunit;
using TechData = Dw3Production.Simulation.TechData;

namespace Dw3.Game.Tests;

public sealed class BattleFinalVisualRuntimeTests
{
    [Fact]
    public void CopiedTechniqueComposerExists()
    {
        Type? type = typeof(Dw3Production.Simulation.TechData).Assembly.GetType("Dw3Production.Simulation.BattleFinalTechniqueComposer");
        Assert.NotNull(type);
        Assert.NotNull(type.GetMethod("Compose", BindingFlags.Static | BindingFlags.NonPublic));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(12)]
    public void ExcludedScriptsKeepDetachedBase(int script)
    {
        var basis = new TechData { Id = 51, Power = 10, Effect = 0 };
        var recorded = new TechData { Script = script, Effect = 17, Element = 31 };
        var visuals = new FinalVisualMappings(new Dictionary<int, FinalVisualMapping>(), new Dictionary<int, FinalVisualMapping>());
        var result = BattleFinalTechniqueComposer.Compose(basis, recorded, 53, visuals);
        Assert.NotSame(basis, result);
        Assert.Equal(0, result.Effect);
        Assert.Equal(0, result.Element);
        Assert.Equal(10, result.Power);
        Assert.Equal(51, basis.Id);
    }

    [Fact]
    public void NullRecordedUsesDetachedBase()
    {
        var basis = new TechData { Id = 51, Power = 10 };
        var visuals = new FinalVisualMappings(new Dictionary<int, FinalVisualMapping>(), new Dictionary<int, FinalVisualMapping>());
        var result = BattleFinalTechniqueComposer.Compose(basis, null, 53, visuals);
        Assert.NotSame(basis, result);
        Assert.Equal(53, result.Id);
        Assert.Equal(10, result.Power);
        Assert.Equal(51, basis.Id);
    }

    [Fact]
    public void EffectTakesPrecedenceAndCatalogueRemainsDetached()
    {
        var basis = new TechData { Id = 51, Script = 6, ScriptEffect = 1, ScriptSound = 2, ScriptStage = 3, Power = 10 };
        var recorded = new TechData { Id = 52, Effect = 17, EffectPower = 19, EffectChance = 21, Element = 31, ElementPower = 33 };
        var visuals = new FinalVisualMappings(new Dictionary<int, FinalVisualMapping> { [17] = new(23, 29, 0) }, new Dictionary<int, FinalVisualMapping> { [31] = new(37, 41, 43) });
        var result = BattleFinalTechniqueComposer.Compose(basis, recorded, 53, visuals);
        Assert.NotSame(basis, result);
        Assert.Equal(53, result.Id);
        Assert.Equal(17, result.Effect);
        Assert.Equal(19, result.EffectPower);
        Assert.Equal(21, result.EffectChance);
        Assert.Equal(31, result.Element);
        Assert.Equal(33, result.ElementPower);
        Assert.Equal(23, result.ScriptEffect);
        Assert.Equal(29, result.ScriptSound);
        Assert.Equal(0, result.ScriptStage);
        var context = ActionSequenceContext.TryCapture(BattleSide.Enemy, result, 61, 62, []);
        Assert.NotNull(context);
        Assert.Equal(23, context.ScriptEffect);
        Assert.Equal(29, context.ScriptSound);
        Assert.Equal(1, basis.ScriptEffect);
        Assert.Equal(3, basis.ScriptStage);
        Assert.Equal(52, recorded.Id);
    }

    [Fact]
    public void ElementMappingAndMissingMappingAreDistinguished()
    {
        var basis = new TechData();
        var recorded = new TechData { Element = 31, ElementPower = 33 };
        var elements = new Dictionary<int, FinalVisualMapping> { [31] = new(37, 41, 43) };
        var visuals = new FinalVisualMappings(new Dictionary<int, FinalVisualMapping>(), elements);
        var result = BattleFinalTechniqueComposer.Compose(basis, recorded, 53, visuals);
        Assert.Equal(37, result.ScriptEffect);
        Assert.Equal(41, result.ScriptSound);
        Assert.Equal(43, result.ScriptStage);
        elements.Clear();
        Assert.Throws<CacheResourceException>(() => BattleFinalTechniqueComposer.Compose(basis, recorded, 53, visuals));
        Assert.Equal(0, basis.Element);
    }

    [Fact]
    public void MissingTablesAreRejected()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        Assert.Throws<CacheResourceException>(() => BattleFinalVisualReader.Read(connection));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(256)]
    public void InvalidKeysAreRejected(int key)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        FinalVisualSchema.Create(connection);
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO battle_final_effect_visuals VALUES ($key,23,29)";
        command.Parameters.AddWithValue("$key", key);
        command.ExecuteNonQuery();
        Assert.Throws<CacheResourceException>(() => BattleFinalVisualReader.Read(connection));
    }

    [Fact]
    public void ReadsBothSyntheticTablesFromDatabase()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        FinalVisualSchema.Create(connection);
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO battle_final_effect_visuals VALUES (17,23,29); INSERT INTO battle_final_element_visuals VALUES (31,37,41,43)";
        command.ExecuteNonQuery();
        FinalVisualMappings result = BattleFinalVisualReader.Read(connection);
        Assert.Equal(new FinalVisualMapping(23, 29, 0), result.Effects[17]);
        Assert.Equal(new FinalVisualMapping(37, 41, 43), result.Elements[31]);
    }
}
